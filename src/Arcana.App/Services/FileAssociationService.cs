using System.Diagnostics;
using System.Runtime.Versioning;
using Microsoft.Win32;
using Serilog;

namespace Arcana.App.Services;

public sealed class FileAssociationService
{
    private static readonly ILogger Log = Serilog.Log.ForContext<FileAssociationService>();
    public const string ProgId = "Arcana.Archive.User";
    private static readonly string[] Extensions = [".zip", ".rar", ".7z"];

    public bool IsSupported => OperatingSystem.IsWindows();

    public bool IsRegistered()
    {
        if (!IsSupported)
            return false;

        return OperatingSystem.IsWindowsVersionAtLeast(5) && IsRegisteredOnWindows();
    }

    [SupportedOSPlatform("windows")]
    private static bool IsRegisteredOnWindows()
    {
        using var key = Registry.CurrentUser.OpenSubKey($@"Software\Classes\{ProgId}\shell\open\command");
        if (!string.Equals(key?.GetValue(null) as string, GetOpenCommand(), StringComparison.OrdinalIgnoreCase))
            return false;

        return Extensions.All(extension =>
        {
            using var openWith = Registry.CurrentUser.OpenSubKey($@"Software\Classes\{extension}\OpenWithProgids");
            return openWith?.GetValueNames().Contains(ProgId, StringComparer.OrdinalIgnoreCase) == true;
        });
    }

    public void Register()
    {
        if (!IsSupported)
            throw new PlatformNotSupportedException("File associations can only be managed on Windows.");

        if (OperatingSystem.IsWindowsVersionAtLeast(5))
            RegisterOnWindows();
    }

    [SupportedOSPlatform("windows")]
    private static void RegisterOnWindows()
    {
        var exePath = Environment.ProcessPath
            ?? throw new InvalidOperationException("Could not determine the Arcana executable path.");
        if (!File.Exists(exePath))
            throw new FileNotFoundException("Arcana executable not found.", exePath);

        Log.Information("Registering Arcana as an archive handler for ZIP, RAR and 7z");
        using (var progId = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{ProgId}"))
        {
            progId.SetValue(null, "Arcana archive");
            progId.SetValue("AppUserModelID", "Arcana.Desktop");
            using var icon = progId.CreateSubKey("DefaultIcon");
            icon.SetValue(null, $"\"{exePath}\",0");
            using var command = progId.CreateSubKey(@"shell\open\command");
            command.SetValue(null, GetOpenCommand(exePath));
        }

        foreach (var extension in Extensions)
        {
            using var openWith = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{extension}\OpenWithProgids");
            openWith.SetValue(ProgId, string.Empty, RegistryValueKind.String);
        }

        BroadcastChange();
        Log.Information("Arcana archive handler registration completed");
    }

    public void Unregister()
    {
        if (!IsSupported)
            throw new PlatformNotSupportedException("File associations can only be managed on Windows.");

        if (OperatingSystem.IsWindowsVersionAtLeast(5))
            UnregisterOnWindows();
    }

    [SupportedOSPlatform("windows")]
    private static void UnregisterOnWindows()
    {
        Log.Information("Removing Arcana archive handler registration for ZIP, RAR and 7z");
        foreach (var extension in Extensions)
        {
            using var key = Registry.CurrentUser.OpenSubKey($@"Software\Classes\{extension}\OpenWithProgids", writable: true);
            key?.DeleteValue(ProgId, throwOnMissingValue: false);
        }

        // Keep the handler key because Windows may still use it as the user's default.
        BroadcastChange();
        Log.Information("Arcana archive handler registration removed");
    }

    public void OpenDefaultApps()
    {
        if (!IsSupported)
            throw new PlatformNotSupportedException("Default apps can only be opened on Windows.");

        Log.Information("Opening Windows default apps settings");
        Process.Start(new ProcessStartInfo("ms-settings:defaultapps") { UseShellExecute = true });
    }

    private static string GetOpenCommand(string? exePath = null)
    {
        exePath ??= Environment.ProcessPath;
        return exePath is null ? string.Empty : $"\"{exePath}\" \"%1\"";
    }

    [SupportedOSPlatform("windows")]
    private static void BroadcastChange()
    {
        const int hwndBroadcast = 0xffff;
        const uint wmSettingChange = 0x001A;
        const uint smtoAbortIfHung = 0x0002;
        SendMessageTimeout(new IntPtr(hwndBroadcast), wmSettingChange, IntPtr.Zero, "Environment",
            smtoAbortIfHung, 500, out _);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern nint SendMessageTimeout(nint hWnd, uint msg, nint wParam, string? lParam,
        uint flags, uint timeout, out nuint result);
}
