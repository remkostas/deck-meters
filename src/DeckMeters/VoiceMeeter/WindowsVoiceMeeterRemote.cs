using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Microsoft.Win32;

namespace DeckMeters.VoiceMeeter;

/// <summary>The Remote API that VoiceMeeter installs with itself. Only reads; nothing in VoiceMeeter is changed.</summary>
[SupportedOSPlatform("windows")]
internal sealed class WindowsVoiceMeeterRemote : IVoiceMeeterRemote
{
    private const string UninstallKey =
        @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\VB:Voicemeeter {17359A74-1236-5467}";

    private const int LevelAfterMute = 2;

    private readonly NoArgs _logout;
    private readonly OutInt _type;
    private readonly NoArgs _parametersChanged;
    private readonly GetFloat _parameter;
    private readonly GetLevel _level;

    public WindowsVoiceMeeterRemote()
    {
        var path = FindLibrary() ?? throw new InvalidOperationException("VoiceMeeter is not installed.");
        var library = NativeLibrary.Load(path);
        _logout = Bind<NoArgs>(library, "VBVMR_Logout");
        _type = Bind<OutInt>(library, "VBVMR_GetVoicemeeterType");
        _parametersChanged = Bind<NoArgs>(library, "VBVMR_IsParametersDirty");
        _parameter = Bind<GetFloat>(library, "VBVMR_GetParameterFloat");
        _level = Bind<GetLevel>(library, "VBVMR_GetLevel");

        // 1 means signed in while VoiceMeeter itself is not running yet, which is fine.
        var result = Bind<NoArgs>(library, "VBVMR_Login")();
        if (result < 0)
        {
            throw new InvalidOperationException($"VoiceMeeter refused the connection (code {result}).");
        }
    }

    public int Edition()
    {
        if (_type(out var edition) != 0)
        {
            return 0;
        }

        _parametersChanged(); // refreshes the values that Muted reads
        return edition;
    }

    public float Peak(int firstChannel, int count)
    {
        var peak = 0f;
        for (var channel = firstChannel; channel < firstChannel + count; channel++)
        {
            if (_level(LevelAfterMute, channel, out var level) == 0)
            {
                peak = Math.Max(peak, level);
            }
        }

        return peak;
    }

    public bool Muted(int strip)
    {
        var name = string.Create(CultureInfo.InvariantCulture, $"Strip[{strip - 1}].Mute\0");
        return _parameter(Encoding.ASCII.GetBytes(name), out var value) == 0 && value > 0.5f;
    }

    // The library stays loaded: it is only used again when the plugin restarts.
    public void Dispose() => _logout();

    private static string? FindLibrary()
        => new[]
            {
                InstallFolder(RegistryView.Registry32),
                InstallFolder(RegistryView.Registry64),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "VB", "Voicemeeter"),
            }
            .OfType<string>()
            .Select(folder => Path.Combine(folder,
                Environment.Is64BitProcess ? "VoicemeeterRemote64.dll" : "VoicemeeterRemote.dll"))
            .FirstOrDefault(File.Exists);

    private static string? InstallFolder(RegistryView view)
    {
        using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
        using var key = machine.OpenSubKey(UninstallKey);
        return key?.GetValue("UninstallString") is string uninstaller
            ? Path.GetDirectoryName(uninstaller.Trim().Trim('"'))
            : null;
    }

    private static T Bind<T>(nint library, string name)
        where T : Delegate
        => Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(library, name));

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int NoArgs();

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int OutInt(out int value);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetFloat(byte[] name, out float value);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetLevel(int type, int channel, out float value);
}
