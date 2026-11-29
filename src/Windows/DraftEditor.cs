using System.Diagnostics;
using System.IO;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Automation;

namespace AccountManager.Windows;

internal static class DraftEditor
{
    internal static void Fill(DesktopPackage package, string marker, string text, CancellationToken cancellation)
    {
        var query = new AndCondition(
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit),
            new PropertyCondition(ValuePattern.ValueProperty, marker),
            new PropertyCondition(ValuePattern.IsReadOnlyProperty, false),
            new PropertyCondition(AutomationElement.IsOffscreenProperty, false));
        var timeout = Stopwatch.StartNew();
        while (timeout.Elapsed < TimeSpan.FromSeconds(25))
        {
            cancellation.ThrowIfCancellationRequested();
            var processes = WindowsDesktop.Running(package);
            try
            {
                foreach (var process in processes)
                {
                    var hwnd = process.MainWindowHandle;
                    if (hwnd == IntPtr.Zero) continue;
                    var window = AutomationElement.FromHandle(hwnd);
                    var editor = window.FindFirst(TreeScope.Descendants, query);
                    if (editor == null || !editor.TryGetCurrentPattern(ValuePattern.Pattern, out var pattern) ||
                        pattern is not ValuePattern field || field.Current.Value != marker) continue;
                    cancellation.ThrowIfCancellationRequested();
                    try { field.SetValue(text); }
                    catch (Exception ex) when (Transient(ex)) { }
                    // Chromium may expose the new accessible value after SetValue returns.
                    string expected = text.ReplaceLineEndings("\n");
                    var settle = Stopwatch.StartNew();
                    while (settle.Elapsed < TimeSpan.FromSeconds(5))
                    {
                        cancellation.ThrowIfCancellationRequested();
                        try
                        {
                            if (field.Current.Value.ReplaceLineEndings("\n") == expected) return;
                        }
                        catch (Exception ex) when (Transient(ex)) { }
                        Thread.Sleep(100);
                    }
                    throw new IOException("DRAFT_UNVERIFIED");
                }
            }
            catch (Exception ex) when (Transient(ex)) { /* A Desktop window or provider is changing. */ }
            finally { foreach (var process in processes) process.Dispose(); }
            Thread.Sleep(200);
        }
        throw new IOException("DRAFT_EDITOR_MISSING");
    }
    private static bool Transient(Exception ex) =>
        ex is InvalidOperationException or COMException or TimeoutException or Win32Exception or ElementNotAvailableException;
}
