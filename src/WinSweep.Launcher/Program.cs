using System.Diagnostics;
using System.Runtime.InteropServices;

namespace WinSweep.Launcher;

internal static class Program
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBoxW(IntPtr hWnd, string text, string caption, uint type);

    private static void Main()
    {
        string root = Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory;
        string appDir = Path.Combine(root, "app");
        string appExe = Path.Combine(appDir, "WinSweep.exe");

        if (!File.Exists(appExe))
        {
            MessageBoxW(IntPtr.Zero,
                "Could not find app\\WinSweep.exe next to this file.\n\n" +
                "Extract the whole zip first, then run WinSweep.exe from the extracted folder.",
                "WinSweep", 0x10);
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(appExe)
            {
                WorkingDirectory = appDir,
                UseShellExecute = false
            });
        }
        catch (Exception ex)
        {
            MessageBoxW(IntPtr.Zero, "WinSweep could not start:\n\n" + ex.Message, "WinSweep", 0x10);
        }
    }
}