using Microsoft.Win32;

namespace EdgeMeter;

// Per-user login startup; does not require administrator rights.
internal sealed class StartupRegistration
{
    readonly string keyPath;
    readonly string command;
    const string ValueName = "EdgeMeter";
    public StartupRegistration(string keyPath = @"Software\Microsoft\Windows\CurrentVersion\Run", string? executable = null)
    {
        this.keyPath = keyPath;
        executable ??= Environment.ProcessPath ?? throw new IOException("実行ファイルの場所を取得できません。");
        command = $"\"{executable}\"";
    }

    public bool IsEnabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(keyPath);
            return string.Equals(key?.GetValue(ValueName) as string, command, StringComparison.OrdinalIgnoreCase);
        }
    }

    public void SetEnabled(bool enabled)
    {
        if (enabled)
        {
            using var key = Registry.CurrentUser.CreateSubKey(keyPath, true);
            key.SetValue(ValueName, command, RegistryValueKind.String);
        }
        else
        {
            using var key = Registry.CurrentUser.OpenSubKey(keyPath, true);
            key?.DeleteValue(ValueName, false);
        }
    }
}
