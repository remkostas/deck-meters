using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace DeckMeters;

/// <summary>
/// One microphone through the Windows Core Audio interfaces. Windows only measures a microphone while a
/// program listens to it, so this opens a shared stream, the same one every other program gets. Only the
/// loudest value of each buffer is kept; the sound itself is never copied elsewhere, stored or sent.
/// The meter of Windows is only used for unusual sound formats: it can ignore the recording volume.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class WindowsMicrophone : IMicrophoneCapture
{
    private const int SilentBuffer = 2;
    private const int Capture = 1;
    private const int Console = 0;
    private const int ActiveDevices = 1;
    private const uint AllContexts = 23;
    private const long BufferDuration = 2_000_000; // 200 ms in units of 100 ns

    private readonly List<object> _comObjects = [];
    private readonly IAudioMeterInformation _meter;
    private readonly IAudioEndpointVolume _volume;
    private readonly IAudioClient _client;
    private readonly IAudioCaptureClient _capture;
    private readonly int _channels;
    private readonly bool _isFloat;
    private float[] _samples = [];
    private float _lastPeak;

    public WindowsMicrophone(string selector, bool useEndpointId = false)
    {
        try
        {
            var devices = Keep((IMMDeviceEnumerator)new MMDeviceEnumerator());
            var device = useEndpointId ? FindById(devices, selector) : Find(devices, selector);
            Name = NameOf(device);
            _meter = Activate<IAudioMeterInformation>(device);
            _volume = Activate<IAudioEndpointVolume>(device);
            _client = Activate<IAudioClient>(device);

            Check(_client.GetMixFormat(out var format));
            try
            {
                (_channels, _isFloat) = ReadFormat(format);
                Check(_client.Initialize(0, 0, BufferDuration, 0, format, IntPtr.Zero));
            }
            finally
            {
                Marshal.FreeCoTaskMem(format);
            }

            var captureId = typeof(IAudioCaptureClient).GUID;
            Check(_client.GetService(ref captureId, out var capture));
            _capture = (IAudioCaptureClient)Keep(capture);
            Check(_client.Start());
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public string Name { get; }

    public (float Peak, bool Muted) Read()
    {
        Check(_capture.GetNextPacketSize(out var frames));
        var peak = frames > 0 ? 0 : _lastPeak; // no new sound yet
        while (frames > 0)
        {
            Check(_capture.GetBuffer(out var data, out var read, out var flags, out _, out _));
            if (_isFloat && (flags & SilentBuffer) == 0)
            {
                peak = Math.Max(peak, Loudest(data, (int)read * _channels));
            }

            Check(_capture.ReleaseBuffer(read));
            Check(_capture.GetNextPacketSize(out frames));
        }

        if (!_isFloat)
        {
            Check(_meter.GetPeakValue(out peak));
        }

        _lastPeak = peak;
        Check(_volume.GetMute(out var muted));
        return (peak, muted != 0);
    }

    public void Dispose()
    {
        _client?.Stop();
        Release(_comObjects);
    }

    private static void Release(List<object> comObjects)
    {
        for (var i = comObjects.Count - 1; i >= 0; i--)
        {
            Marshal.ReleaseComObject(comObjects[i]);
        }

        comObjects.Clear();
    }

    private float Loudest(IntPtr data, int count)
    {
        if (_samples.Length < count)
        {
            _samples = new float[count];
        }

        Marshal.Copy(data, _samples, 0, count);
        var peak = 0f;
        foreach (var sample in _samples.AsSpan(0, count))
        {
            peak = Math.Max(peak, Math.Abs(sample));
        }

        return peak;
    }

    /// <summary>Reads WAVEFORMATEX, and the sub format behind it when the first field says so.</summary>
    private static (int Channels, bool IsFloat) ReadFormat(IntPtr format)
    {
        const int floatTag = 3;
        const int extensibleTag = 0xFFFE;
        var tag = (ushort)Marshal.ReadInt16(format);
        if (tag == extensibleTag)
        {
            tag = (ushort)Marshal.ReadInt16(format, 24);
        }

        return (Marshal.ReadInt16(format, 2), tag == floatTag && Marshal.ReadInt16(format, 14) == 32);
    }

    private IMMDevice Find(IMMDeviceEnumerator devices, string namePart)
    {
        if (namePart.Length == 0)
        {
            Check(devices.GetDefaultAudioEndpoint(Capture, Console, out var standard));
            return Keep(standard);
        }

        Check(devices.EnumAudioEndpoints(Capture, ActiveDevices, out var list));
        Keep(list);
        Check(list.GetCount(out var count));
        for (uint i = 0; i < count; i++)
        {
            Check(list.Item(i, out var device));
            Keep(device);
            if (NameOf(device).Contains(namePart, StringComparison.OrdinalIgnoreCase))
            {
                return device;
            }
        }

        throw new InvalidOperationException($"No connected microphone has \"{namePart}\" in its name.");
    }

    /// <summary>Returns the active endpoint id behind a name choice or Windows default.</summary>
    public static string ResolveDeviceId(string namePart)
    {
        var comObjects = new List<object>();
        try
        {
            var devices = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            comObjects.Add(devices);
            IMMDevice selected;
            if (namePart.Length == 0)
            {
                Check(devices.GetDefaultAudioEndpoint(Capture, Console, out selected));
                comObjects.Add(selected);
            }
            else
            {
                Check(devices.EnumAudioEndpoints(Capture, ActiveDevices, out var list));
                comObjects.Add(list);
                Check(list.GetCount(out var count));
                selected = null!;
                for (uint i = 0; i < count; i++)
                {
                    Check(list.Item(i, out var candidate));
                    comObjects.Add(candidate);
                    if (NameOf(candidate).Contains(namePart, StringComparison.OrdinalIgnoreCase))
                    {
                        selected = candidate;
                        break;
                    }
                }
                if (selected is null)
                    throw new InvalidOperationException($"No connected microphone has \"{namePart}\" in its name.");
            }

            Check(selected.GetId(out var id));
            return id;
        }
        finally
        {
            Release(comObjects);
        }
    }

    private IMMDevice FindById(IMMDeviceEnumerator devices, string id)
    {
        Check(devices.EnumAudioEndpoints(Capture, ActiveDevices, out var list));
        Keep(list);
        Check(list.GetCount(out var count));
        for (uint i = 0; i < count; i++)
        {
            Check(list.Item(i, out var device));
            Keep(device);
            Check(device.GetId(out var candidate));
            if (StringComparer.OrdinalIgnoreCase.Equals(candidate, id)) return device;
        }
        throw new InvalidOperationException("The selected microphone is not connected.");
    }

    /// <summary>The connected microphones, as Windows names them.</summary>
    public static IReadOnlyList<string> Names()
    {
        var comObjects = new List<object>();
        try
        {
            var devices = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            comObjects.Add(devices);
            Check(devices.EnumAudioEndpoints(Capture, ActiveDevices, out var list));
            comObjects.Add(list);
            Check(list.GetCount(out var count));
            var names = new List<string>();
            for (uint i = 0; i < count; i++)
            {
                Check(list.Item(i, out var device));
                comObjects.Add(device);
                if (NameOf(device) is { Length: > 0 } name)
                {
                    names.Add(name);
                }
            }

            return names;
        }
        finally
        {
            Release(comObjects);
        }
    }

    private static string NameOf(IMMDevice device)
    {
        Check(device.OpenPropertyStore(0, out var properties));
        var key = new PropertyKey { Format = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), Id = 14 };
        PropVariant value = default;
        try
        {
            Check(properties.GetValue(ref key, out value));
            return value.Type == 31 ? Marshal.PtrToStringUni(value.Pointer) ?? string.Empty : string.Empty;
        }
        finally
        {
            PropVariantClear(ref value);
            Marshal.ReleaseComObject(properties);
        }
    }

    private T Activate<T>(IMMDevice device)
        where T : class
    {
        var id = typeof(T).GUID;
        Check(device.Activate(ref id, AllContexts, IntPtr.Zero, out var instance));
        return (T)Keep(instance);
    }

    private T Keep<T>(T comObject)
        where T : class
    {
        _comObjects.Add(comObject);
        return comObject;
    }

    private static void Check(int result) => Marshal.ThrowExceptionForHR(result);

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PropVariant value);

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyKey
    {
        public Guid Format;
        public uint Id;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropVariant
    {
        public ushort Type;
        public ushort Reserved1;
        public ushort Reserved2;
        public ushort Reserved3;
        public IntPtr Pointer;
        public IntPtr Second;
    }

    // The order of the methods below is the binary interface. Unused ones stay as placeholders.
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class MMDeviceEnumerator;

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int flow, int states, out IMMDeviceCollection devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceCollection
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int Item(uint index, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid id, uint context, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object instance);
        [PreserveSig] int OpenPropertyStore(uint access, out IPropertyStore properties);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index, out PropertyKey key);
        [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant value);
    }

    [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioMeterInformation
    {
        [PreserveSig] int GetPeakValue(out float peak);
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolume
    {
        [PreserveSig] int RegisterControlChangeNotify(IntPtr notify);
        [PreserveSig] int UnregisterControlChangeNotify(IntPtr notify);
        [PreserveSig] int GetChannelCount(out uint count);
        [PreserveSig] int SetMasterVolumeLevel(float level, IntPtr context);
        [PreserveSig] int SetMasterVolumeLevelScalar(float level, IntPtr context);
        [PreserveSig] int GetMasterVolumeLevel(out float level);
        [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
        [PreserveSig] int SetChannelVolumeLevel(uint channel, float level, IntPtr context);
        [PreserveSig] int SetChannelVolumeLevelScalar(uint channel, float level, IntPtr context);
        [PreserveSig] int GetChannelVolumeLevel(uint channel, out float level);
        [PreserveSig] int GetChannelVolumeLevelScalar(uint channel, out float level);
        [PreserveSig] int SetMute(int mute, IntPtr context);
        [PreserveSig] int GetMute(out int mute);
    }

    [ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioClient
    {
        [PreserveSig] int Initialize(int shareMode, uint flags, long bufferDuration, long period, IntPtr format, IntPtr session);
        [PreserveSig] int GetBufferSize(out uint frames);
        [PreserveSig] int GetStreamLatency(out long latency);
        [PreserveSig] int GetCurrentPadding(out uint frames);
        [PreserveSig] int IsFormatSupported(int shareMode, IntPtr format, IntPtr closest);
        [PreserveSig] int GetMixFormat(out IntPtr format);
        [PreserveSig] int GetDevicePeriod(out long standard, out long minimum);
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
        [PreserveSig] int Reset();
        [PreserveSig] int SetEventHandle(IntPtr handle);
        [PreserveSig] int GetService(ref Guid id, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    }

    [ComImport, Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioCaptureClient
    {
        [PreserveSig] int GetBuffer(out IntPtr data, out uint frames, out uint flags, out long devicePosition, out long time);
        [PreserveSig] int ReleaseBuffer(uint frames);
        [PreserveSig] int GetNextPacketSize(out uint frames);
    }
}
