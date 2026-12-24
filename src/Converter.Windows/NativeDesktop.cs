using System.Diagnostics;
using System.IO;
using System.Windows.Automation;
using Converter.Core;
using Microsoft.Win32;

namespace Converter.Windows;

// Conservative English UIA preview. Never uses global input or kills a process.
public sealed class NativeDesktop : INativeDesktop, IDisposable
{
    private Mutex? gate;
    private string? executable;
    private int dismissals;
    public string Version { get; private set; } = "unknown";
    const string StorePackagesKey = @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages";
    const string StorePackagePrefix = "Microsoft.MicrosoftPowerBIDesktop_";
    static string? FindStoreExecutable()
    {
        try
        {
            using var packages = Registry.CurrentUser.OpenSubKey(StorePackagesKey);
            if (packages != null)
            {
                foreach (var name in packages.GetSubKeyNames().OrderByDescending(x => x, StringComparer.OrdinalIgnoreCase))
                {
                    if (!name.StartsWith(StorePackagePrefix, StringComparison.OrdinalIgnoreCase)) continue;
                    using var package = packages.OpenSubKey(name);
                    if (package?.GetValue("PackageRootFolder") is not string root) continue;
                    var exe = Path.Combine(root, "bin", "PBIDesktop.exe");
                    if (File.Exists(exe)) return exe;
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        // Registered Store app execution alias; resolves to the installed package executable.
        var alias = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\WindowsApps\PBIDesktopStore.exe");
        return File.Exists(alias) ? alias : null;
    }
    static string? FindExecutable()
    {
        var msi = new[] {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Microsoft Power BI Desktop\bin\PBIDesktop.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"Microsoft Power BI Desktop\bin\PBIDesktop.exe")
        }.FirstOrDefault(File.Exists);
        return msi ?? FindStoreExecutable();
    }
    static bool DesktopRunning()
    {
        var processes = Process.GetProcessesByName("PBIDesktop");
        try { return processes.Length != 0; }
        finally { foreach (var p in processes) p.Dispose(); }
    }
    public void Preflight()
    {
        if (!Environment.UserInteractive) throw new BlockedException("INTERACTIVE_WINDOWS_REQUIRED");
        if (gate != null) throw new BlockedException("SESSION_ALREADY_ACQUIRED");
        gate = new Mutex(false, @"Local\PowerBIProjectConverter");
        bool acquired;
        try { acquired = gate.WaitOne(0); } catch (AbandonedMutexException) { acquired = true; }
        if (!acquired) { gate.Dispose(); gate = null; throw new BlockedException("CONVERTER_ALREADY_RUNNING"); }
        if (DesktopRunning()) throw new BlockedException("CLOSE_POWER_BI_DESKTOP_MANUALLY");
        executable = FindExecutable() ?? throw new BlockedException("DESKTOP_INSTALL_NOT_FOUND");
        Version = FileVersionInfo.GetVersionInfo(executable).FileVersion is { Length: > 0 } version ? version : "unknown";
    }
    public void Dispose()
    {
        if (gate != null) { gate.ReleaseMutex(); gate.Dispose(); gate = null; }
    }
    static AutomationElement[] All(AutomationElement root, TreeScope scope, Condition condition) =>
        root.FindAll(scope, condition).Cast<AutomationElement>().ToArray();
    static bool Visible(AutomationElement a) => !a.Current.IsOffscreen && a.Current.IsEnabled;
    static bool Named(AutomationElement a, params string[] names) =>
        names.Any(n => string.Equals(n, a.Current.Name.Trim(), StringComparison.OrdinalIgnoreCase));
    static AutomationElement? MainAny(Process p)
    {
        p.Refresh();
        if (p.HasExited || p.MainWindowHandle == IntPtr.Zero) return null;
        try
        {
            var a = AutomationElement.FromHandle(p.MainWindowHandle);
            return a.Current.ProcessId == p.Id && !a.Current.IsOffscreen ? a : null;
        }
        catch (ElementNotAvailableException) { return null; }
    }
    static AutomationElement? Main(Process p)
    {
        var a = MainAny(p);
        try { return a != null && a.Current.IsEnabled ? a : null; }
        catch (ElementNotAvailableException) { return null; }
    }
    static AutomationElement[] OwnedWindows(int pid)
    {
        var found = new List<AutomationElement>();
        AutomationElement[] tops;
        try { tops = All(AutomationElement.RootElement, TreeScope.Children, new PropertyCondition(AutomationElement.ProcessIdProperty, pid)); }
        catch (ElementNotAvailableException) { return []; }
        foreach (var w in tops)
        {
            try
            {
                if (w.Current.ControlType == ControlType.Window && !w.Current.IsOffscreen &&
                    !IsKnownEmptyWebViewDialogHost(w)) found.Add(w);
                foreach (var nested in All(w, TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Window)))
                {
                    try
                    {
                        if (nested.Current.ProcessId == pid && !nested.Current.IsOffscreen &&
                            !IsKnownEmptyWebViewDialogHost(nested)) found.Add(nested);
                    }
                    catch (ElementNotAvailableException) { }
                }
            }
            catch (ElementNotAvailableException) { }
        }
        var unique = new List<AutomationElement>();
        foreach (var a in found) if (!unique.Any(x => Same(x, a))) unique.Add(a);
        return unique.ToArray();
    }
    static bool IsLoadingSplash(AutomationElement a)
    {
        try
        {
            if (a.Current.ControlType != ControlType.Window || a.Current.AutomationId != "SplashScreen") return false;
            return All(a, TreeScope.Descendants, Condition.TrueCondition)
                .Any(x => x.Current.ControlType == ControlType.Pane && Named(x, "Loading Power BI Desktop"));
        }
        catch (ElementNotAvailableException) { return false; }
    }
    static bool IsMainWindow(AutomationElement a)
    {
        try { return a.Current.ControlType == ControlType.Window && a.Current.AutomationId == "MainWindow"; }
        catch (ElementNotAvailableException) { return false; }
    }
    static bool SameControl(AutomationElement a, AutomationElement b)
    {
        try
        {
            return a.Current.ControlType == b.Current.ControlType &&
                string.Equals(a.Current.Name.Trim(), b.Current.Name.Trim(), StringComparison.OrdinalIgnoreCase) &&
                string.Equals(a.Current.AutomationId, b.Current.AutomationId, StringComparison.Ordinal) &&
                a.Current.BoundingRectangle == b.Current.BoundingRectangle;
        }
        catch (ElementNotAvailableException) { return false; }
    }
    static AutomationElement? Find(AutomationElement root, ControlType[] types, params string[] names)
    {
        var candidates = new List<AutomationElement>();
        AutomationElement[] all;
        try { all = All(root, TreeScope.Descendants, Condition.TrueCondition); }
        catch (ElementNotAvailableException) { return null; }
        foreach (var a in all)
        {
            try
            {
                if (Visible(a) && types.Contains(a.Current.ControlType) && Named(a, names)) candidates.Add(a);
            }
            catch (ElementNotAvailableException) { }
        }
        if (candidates.Count > 1 && candidates.Any(a => !SameControl(a, candidates[0])))
            throw new BlockedException("AMBIGUOUS_UI_CONTROL");
        return candidates.FirstOrDefault();
    }
    static AutomationElement? FindField(AutomationElement root, ControlType type, string[] ids, params string[] names)
    {
        var candidates = new List<AutomationElement>();
        AutomationElement[] all;
        try { all = All(root, TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, type)); }
        catch (ElementNotAvailableException) { return null; }
        foreach (var a in all)
        {
            try
            {
                if (Visible(a) && (ids.Contains(a.Current.AutomationId) || Named(a, names))) candidates.Add(a);
            }
            catch (ElementNotAvailableException) { }
        }
        if (candidates.Count > 1) throw new BlockedException("AMBIGUOUS_DIALOG_FIELD");
        return candidates.SingleOrDefault();
    }
    static void Activate(AutomationElement a)
    {
        if (!Visible(a)) throw new BlockedException("UI_ACTION_NOT_AVAILABLE");
        if (a.TryGetCurrentPattern(InvokePattern.Pattern, out var pattern))
        {
            ((InvokePattern)pattern).Invoke();
            return;
        }
        if (a.TryGetCurrentPattern(SelectionItemPattern.Pattern, out pattern))
        {
            ((SelectionItemPattern)pattern).Select();
            return;
        }
        if (a.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out pattern))
        {
            ((ExpandCollapsePattern)pattern).Expand();
            return;
        }
        throw new BlockedException("UI_ACTION_NOT_AVAILABLE");
    }
    static bool TryActivate(AutomationElement? a)
    {
        if (a == null) return false;
        try { Activate(a); return true; }
        catch (ElementNotAvailableException) { return false; }
    }
    static void Select(AutomationElement a)
    {
        if (!a.TryGetCurrentPattern(SelectionItemPattern.Pattern, out var pattern))
            throw new BlockedException("UI_SELECT_NOT_AVAILABLE");
        ((SelectionItemPattern)pattern).Select();
    }
    static bool Same(AutomationElement a, AutomationElement b)
    {
        try { return Automation.Compare(a, b); }
        catch (ElementNotAvailableException) { return false; }
    }
    static bool IsSaveDialog(AutomationElement a, AutomationElement main)
    {
        try { return !Same(a, main) && Named(a, "Save As", "Save"); }
        catch (ElementNotAvailableException) { return false; }
    }
    const int MaxDialogRoundsPerCheck = 8;
    const int UnknownDialogSettleMs = 3000;
    const int ApprovedDialogSettleMs = 6000;
    static DialogDecision Decision(AutomationElement dialog)
    {
        string title = "";
        try { title = dialog.Current.Name ?? ""; } catch (ElementNotAvailableException) { }
        var controls = new List<DialogControlInfo>();
        AutomationElement[] all;
        try { all = All(dialog, TreeScope.Descendants, Condition.TrueCondition); }
        catch (ElementNotAvailableException) { return DialogPolicy.Classify(title, controls); }
        foreach (var a in all)
        {
            try
            {
                if (a.Current.IsOffscreen) continue;
                var name = a.Current.Name ?? "";
                var id = a.Current.AutomationId ?? "";
                var password = a.Current.ControlType == ControlType.Edit && a.Current.IsPassword;
                if (!password && string.IsNullOrWhiteSpace(name)) continue;
                controls.Add(new DialogControlInfo(a.Current.ControlType.ProgrammaticName, name, id, a.Current.IsEnabled, password));
                if (controls.Count >= 400) break;
            }
            catch (ElementNotAvailableException) { }
        }
        // Legacy IE-hosted dialogs expose only unnamed panes in UIA; read MSAA content too.
        // Missing/partial/predefined-unsafe MSAA information fails closed, never guesses.
        try
        {
            var handle = dialog.Current.NativeWindowHandle;
            if (handle != 0)
            {
                var legacy = LegacyHtmlAccessibility.ReadDialog(new IntPtr(handle));
                var blockCode = LegacyHtmlAccessibility.BlockCode(legacy.Status);
                if (blockCode != null) return DialogDecision.Block(blockCode);
                if (legacy.Status == LegacyReadStatus.Complete) controls.AddRange(legacy.Controls);
            }
        }
        catch (ElementNotAvailableException) { return DialogDecision.Block("LEGACY_ACCESSIBILITY_UNAVAILABLE"); }
        return DialogPolicy.Classify(title, controls);
    }
    const string WebViewDialogHostUrl = "ms-pbi.pbi.microsoft.com/minerva/desktopDialogHost.html";
    static bool IsKnownEmptyWebViewDialogHost(AutomationElement w)
    {
        // Desktop keeps a small persistent WebView2 dialog host window alive after a WebView dialog
        // (such as the Q&A announcement) closes its content. Recognize only that exact host when it
        // has no visible named content besides its wrapper panes; any real dialog content keeps it
        // in the dialog set and is classified normally.
        try
        {
            if (w.Current.ControlType != ControlType.Window) return false;
            if (!string.IsNullOrWhiteSpace(w.Current.Name)) return false;
            AutomationElement[] all;
            try { all = All(w, TreeScope.Descendants, Condition.TrueCondition); }
            catch (Exception e) when (e is ElementNotAvailableException or InvalidOperationException or System.Runtime.InteropServices.COMException) { return false; }
            var sawHost = false;
            foreach (var a in all)
            {
                string name;
                try
                {
                    if (a.Current.IsOffscreen) continue;
                    name = (a.Current.Name ?? "").Trim();
                }
                catch (Exception e) when (e is ElementNotAvailableException or InvalidOperationException or System.Runtime.InteropServices.COMException) { continue; }
                if (name.Length == 0) continue;
                if (string.Equals(name, WebViewDialogHostUrl, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(name, WebViewDialogHostUrl + " - Web content", StringComparison.OrdinalIgnoreCase))
                {
                    sawHost = true;
                    continue;
                }
                return false;
            }
            return sawHost;
        }
        catch (Exception e) when (e is ElementNotAvailableException or InvalidOperationException or System.Runtime.InteropServices.COMException) { return false; }
    }
    static bool Closed(AutomationElement w)
    {
        try { return w.Current.IsOffscreen; }
        catch (ElementNotAvailableException) { return true; }
        catch (InvalidOperationException) { return true; }
    }
    static bool Dismissed(AutomationElement w) => Closed(w) || IsKnownEmptyWebViewDialogHost(w);
    static bool WaitClosed(AutomationElement w, int milliseconds)
    {
        var watch = Stopwatch.StartNew();
        while (true)
        {
            if (Dismissed(w)) return true;
            if (watch.ElapsedMilliseconds >= milliseconds) return false;
            Thread.Sleep(150);
        }
    }
    static AutomationElement? FindDismissButton(AutomationElement dialog, IReadOnlyList<string> preferred)
    {
        AutomationElement[] buttons;
        try { buttons = All(dialog, TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button)); }
        catch (ElementNotAvailableException) { return null; }
        var enabled = new List<AutomationElement>();
        foreach (var b in buttons)
        {
            try { if (b.Current.IsEnabled && !b.Current.IsOffscreen) enabled.Add(b); }
            catch (ElementNotAvailableException) { }
        }
        foreach (var wanted in preferred)
        {
            var matches = enabled.Where(b =>
            {
                try
                {
                    return string.Equals(DialogPolicy.Normalize(b.Current.Name), wanted, StringComparison.Ordinal) ||
                           string.Equals(DialogPolicy.Normalize(b.Current.AutomationId), wanted, StringComparison.Ordinal);
                }
                catch (ElementNotAvailableException) { return false; }
            }).ToList();
            var unique = new List<AutomationElement>();
            foreach (var m in matches) if (!unique.Any(u => Same(u, m))) unique.Add(m);
            if (unique.Count == 1) return unique[0];
            if (unique.Count > 1)
            {
                var titleBar = unique.Where(b =>
                {
                    try { return string.Equals(b.Current.AutomationId, "Close", StringComparison.OrdinalIgnoreCase); }
                    catch (ElementNotAvailableException) { return false; }
                }).ToList();
                if (titleBar.Count == 1) return titleBar[0];
                throw new BlockedException("AMBIGUOUS_DIALOG_CONTROL");
            }
        }
        return null;
    }
    static void DismissDialogElement(AutomationElement dialog, DialogDecision decision)
    {
        var button = FindDismissButton(dialog, decision.PreferredButtons);
        if (button != null)
        {
            try
            {
                Activate(button);
                if (WaitClosed(dialog, 4000)) return;
            }
            catch (Exception e) when (e is ElementNotAvailableException or InvalidOperationException or System.Runtime.InteropServices.COMException or TimeoutException)
            {
                if (Closed(dialog)) return;
            }
        }
        // Legacy IE-hosted dialogs may have no UIA buttons; use only an exact, enabled,
        // allow-listed MSAA decline button from the positively owned dialog.
        try
        {
            var handle = dialog.Current.NativeWindowHandle;
            if (handle != 0)
            {
                var result = LegacyHtmlAccessibility.InvokeDismissButton(new IntPtr(handle), decision.PreferredButtons);
                switch (result)
                {
                    case LegacyHtmlAccessibility.InvokeResult.Invoked:
                        if (WaitClosed(dialog, 4000)) return;
                        break;
                    case LegacyHtmlAccessibility.InvokeResult.Ambiguous:
                        throw new BlockedException("AMBIGUOUS_DIALOG_CONTROL");
                    case LegacyHtmlAccessibility.InvokeResult.Incomplete:
                        throw new BlockedException("LEGACY_ACCESSIBILITY_INCOMPLETE");
                    case LegacyHtmlAccessibility.InvokeResult.Unavailable:
                        throw new BlockedException("LEGACY_ACCESSIBILITY_UNAVAILABLE");
                    case LegacyHtmlAccessibility.InvokeResult.CredentialProtected:
                        throw new BlockedException("CREDENTIAL_PROMPT_BLOCKED");
                }
            }
        }
        catch (ElementNotAvailableException) { if (Closed(dialog)) return; }
        // No title-bar WindowPattern.Close fallback: only an explicitly approved decline
        // control from the matched signature may be invoked.
        if (!Dismissed(dialog)) throw new BlockedException("DIALOG_NOT_DISMISSED");
    }
    void DismissOwnedDialog(Process p, AutomationElement dialog)
    {
        // A just-created dialog can be briefly empty before its HTML/WebView content and buttons load.
        // Re-classify and retry only for a bounded settle window; always fail closed afterward.
        var watch = Stopwatch.StartNew();
        var counted = false;
        while (true)
        {
            if (Dismissed(dialog))
            {
                NoOtherDesktopProcess(p);
                return;
            }
            var decision = Decision(dialog);
            if (decision.Kind != DialogDecisionKind.Dismiss)
            {
                if (decision.Code == "UNEXPECTED_DESKTOP_DIALOG" && watch.ElapsedMilliseconds < UnknownDialogSettleMs)
                {
                    Thread.Sleep(150);
                    continue;
                }
                throw new BlockedException(decision.Code);
            }
            if (!counted)
            {
                if (dismissals >= DialogPolicy.MaxDismissalsPerFile) throw new BlockedException("DIALOG_DISMISS_LIMIT");
                dismissals++;
                counted = true;
            }
            try
            {
                DismissDialogElement(dialog, decision);
                NoOtherDesktopProcess(p);
                return;
            }
            catch (BlockedException e) when (e.Message is "DIALOG_NOT_DISMISSED" or "AMBIGUOUS_DIALOG_CONTROL" or "UI_ACTION_NOT_AVAILABLE")
            {
                if (Dismissed(dialog))
                {
                    NoOtherDesktopProcess(p);
                    return;
                }
                if (watch.ElapsedMilliseconds >= ApprovedDialogSettleMs) throw;
                Thread.Sleep(200);
            }
        }
    }
    static bool MainLike(AutomationElement a)
    {
        try
        {
            if (a.Current.ControlType != ControlType.Window) return false;
            if (IsMainWindow(a)) return true;
            return Find(a, [ControlType.Button, ControlType.MenuItem, ControlType.TabItem], "File") != null;
        }
        catch (ElementNotAvailableException) { return false; }
    }
    void CheckWindows(Process p, AutomationElement main, bool expectSaveDialog, out AutomationElement? saveDialog)
    {
        for (var round = 0; ; round++)
        {
            // Classify one window snapshot so a dialog appearing between queries is not "unexpected".
            var windows = OwnedWindows(p.Id);
            AutomationElement? found = null;
            if (expectSaveDialog)
            {
                var dialogs = windows.Where(a => IsSaveDialog(a, main)).ToArray();
                if (dialogs.Length > 1) throw new BlockedException("AMBIGUOUS_SAVE_DIALOG");
                found = dialogs.SingleOrDefault();
            }
            var extra = windows.Where(a => !Same(a, main) && (found == null || !Same(a, found))).ToArray();
            if (extra.Length == 0)
            {
                NoOtherDesktopProcess(p);
                saveDialog = found;
                return;
            }
            if (round >= MaxDialogRoundsPerCheck) throw new BlockedException("DIALOG_DISMISS_LIMIT");
            DismissOwnedDialog(p, extra[0]);
        }
    }
    static void NoOtherDesktopProcess(Process p)
    {
        if (Process.GetProcessesByName("PBIDesktop") is var processes)
        {
            try { if (processes.Any(x => x.Id != p.Id)) throw new BlockedException("DESKTOP_OWNERSHIP_UNCERTAIN"); }
            finally { foreach (var x in processes) x.Dispose(); }
        }
    }
    void NoUnexpectedStartupWindow(Process p, AutomationElement current)
    {
        // Startup may briefly show the positively identified loading splash and main window.
        var unexpected = OwnedWindows(p.Id).Where(a => !Same(a, current) && !IsLoadingSplash(a) && !MainLike(a)).ToArray();
        if (unexpected.Length != 0)
        {
            DismissOwnedDialog(p, unexpected[0]);
            return;
        }
        NoOtherDesktopProcess(p);
    }
    void EnsureDialog(Process p, AutomationElement main, AutomationElement dialog)
    {
        CheckWindows(p, main, true, out var active);
        if (active == null || !Same(active, dialog)) throw new BlockedException("UNEXPECTED_DESKTOP_DIALOG");
    }
    static T Wait<T>(Process p, Stopwatch watch, TimeSpan timeout, CancellationToken token, Func<T?> read, string code) where T : class
    {
        while (watch.Elapsed < timeout)
        {
            token.ThrowIfCancellationRequested();
            if (p.HasExited) throw new BlockedException("DESKTOP_EXITED");
            try { var value = read(); if (value != null) return value; }
            catch (ElementNotAvailableException) { }
            Thread.Sleep(400);
        }
        throw new BlockedException(code);
    }
    static string? TryValidateOutput(string path, CancellationToken token)
    {
        try { return ProjectFiles.ValidateOutput(path, token); }
        catch (OperationCanceledException) { throw; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or
            KeyNotFoundException or InvalidOperationException or ArgumentException) { return null; }
    }
    static DateTime NewestWriteUtc(string saved)
    {
        var newest = File.Exists(saved) ? File.GetLastWriteTimeUtc(saved) : DateTime.MinValue;
        try
        {
            foreach (var member in ProjectFiles.Members(saved))
            {
                if (!File.Exists(member)) continue;
                var value = File.GetLastWriteTimeUtc(member);
                if (value > newest) newest = value;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or
            KeyNotFoundException or InvalidOperationException or ArgumentException) { }
        return newest;
    }
    void FlushNativeProject(Process p, AutomationElement main, string saved, Stopwatch timer, TimeSpan timeout, CancellationToken token)
    {
        // Desktop can keep its just-saved PBIP marked dirty; save once more in place before closing.
        var save = Wait(p, timer, timeout, token, () =>
        {
            CheckWindows(p, main, false, out _);
            var a = Main(p);
            if (a == null) return null;
            return Find(a, [ControlType.Button], "Save");
        }, "PROJECT_SAVE_NOT_FOUND");
        var before = NewestWriteUtc(saved);
        if (!TryActivate(save)) throw new BlockedException("PROJECT_SAVE_NOT_CONFIRMED");
        var started = Stopwatch.StartNew();
        var wrote = false;
        string? previous = null;
        while (true)
        {
            token.ThrowIfCancellationRequested();
            if (p.HasExited) throw new BlockedException("DESKTOP_EXITED");
            var a = MainAny(p);
            if (a != null) CheckWindows(p, a, false, out _);
            if (NewestWriteUtc(saved) > before) wrote = true;
            if (wrote)
            {
                var current = TryValidateOutput(saved, token);
                if (current != null && current == previous) return;
                previous = current;
                if (timer.Elapsed >= timeout) throw new BlockedException("OUTPUT_STILL_CHANGING");
                Thread.Sleep(600);
                continue;
            }
            // A clean project may not rewrite the file; accept a no-op only after a quiet window.
            if (started.ElapsedMilliseconds >= 5000 && Main(p) != null)
            {
                if (TryValidateOutput(saved, token) == null) throw new BlockedException("OUTPUT_INVALID");
                return;
            }
            if (timer.Elapsed >= timeout) throw new BlockedException("PROJECT_SAVE_NOT_CONFIRMED");
            Thread.Sleep(250);
        }
    }
    public void Convert(string stagedInput, string outputFile, TimeSpan timeout, CancellationToken token, Action<string> stage)
    {
        if (executable == null || gate == null || DesktopRunning()) throw new BlockedException("DESKTOP_PREFLIGHT_REQUIRED");
        token.ThrowIfCancellationRequested();
        var start = new ProcessStartInfo(executable) { UseShellExecute = false };
        start.ArgumentList.Add(stagedInput);
        using var p = Process.Start(start) ?? throw new BlockedException("DESKTOP_START_FAILED");
        if (Version == "unknown")
        {
            try
            {
                var file = p.MainModule?.FileName;
                if (file != null && FileVersionInfo.GetVersionInfo(file).FileVersion is { Length: > 0 } version) Version = version;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) { }
        }
        dismissals = 0;
        var timer = Stopwatch.StartNew();
        stage("Opening staged copy");
        var main = Wait(p, timer, timeout, token, () =>
        {
            var a = Main(p);
            if (a == null)
            {
                var pending = MainAny(p);
                if (pending != null) NoUnexpectedStartupWindow(p, pending);
                return null;
            }
            if (!MainLike(a) && !IsLoadingSplash(a))
            {
                DismissOwnedDialog(p, a);
                return null;
            }
            NoUnexpectedStartupWindow(p, a);
            return a.Current.Name.Contains(Path.GetFileNameWithoutExtension(stagedInput), StringComparison.OrdinalIgnoreCase) &&
                Find(a, [ControlType.Button,ControlType.MenuItem,ControlType.TabItem], "File") != null ? a : null;
        }, "DESKTOP_NOT_READY");
        token.ThrowIfCancellationRequested();
        CheckWindows(p, main, false, out _);
        stage("Opening native Save As");
        Wait(p, timer, timeout, token, () =>
        {
            var file = Find(main, [ControlType.Button, ControlType.MenuItem, ControlType.TabItem], "File");
            return TryActivate(file) ? file : null;
        }, "FILE_MENU_NOT_FOUND");
        Wait(p, timer, timeout, token, () =>
        {
            CheckWindows(p, main, false, out _);
            var saveAs = Find(main, [ControlType.Button, ControlType.MenuItem, ControlType.TabItem], "Save As", "Save as");
            return TryActivate(saveAs) ? saveAs : null;
        }, "SAVE_AS_NOT_FOUND");
        bool browseInvoked = false;
        var dialog = Wait(p, timer, timeout, token, () =>
        {
            CheckWindows(p, main, true, out var d);
            if (d != null) return d;
            if (!browseInvoked)
            {
                var browse = Find(main, [ControlType.Button, ControlType.MenuItem], "Browse", "Browse this device");
                if (TryActivate(browse)) browseInvoked = true;
            }
            return null;
        }, "SAVE_DIALOG_NOT_FOUND");
        stage("Choosing output format");
        var combo = Wait(p, timer, timeout, token, () => FindField(dialog, ControlType.ComboBox,
            ["1136", "FileTypeControlHost"], "Save as type", "Save as type:"), "TYPE_COMBO_NOT_FOUND");
        var ext = Path.GetExtension(outputFile);
        Wait(p, timer, timeout, token, () =>
        {
            EnsureDialog(p, main, dialog);
            var options = All(dialog, TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem))
                .Where(a => a.Current.IsEnabled && a.Current.Name.Contains("(*" + ext + ")", StringComparison.OrdinalIgnoreCase)).ToArray();
            if (options.Length > 1) throw new BlockedException("AMBIGUOUS_FORMAT");
            var option = options.SingleOrDefault();
            if (option == null) return null;
            try { Select(option); return option; }
            catch (ElementNotAvailableException) { return null; }
        }, "REQUESTED_FORMAT_NOT_FOUND");
        Wait(p, timer, timeout, token, () =>
        {
            EnsureDialog(p, main, dialog);
            if (!combo.TryGetCurrentPattern(SelectionPattern.Pattern, out var selected))
                throw new BlockedException("FORMAT_NOT_CONFIRMED");
            return ((SelectionPattern)selected).Current.GetSelection()
                .Any(a => a.Current.Name.Contains("(*" + ext + ")", StringComparison.OrdinalIgnoreCase)) ? combo : null;
        }, "FORMAT_NOT_CONFIRMED");
        Wait(p, timer, timeout, token, () => FindField(dialog, ControlType.Edit,
            ["1148", "1001"], "File name", "File name:"), "FILENAME_FIELD_NOT_FOUND");
        Wait(p, timer, timeout, token, () =>
        {
            EnsureDialog(p, main, dialog);
            var field = FindField(dialog, ControlType.Edit, ["1148", "1001"], "File name", "File name:");
            if (field == null) return null;
            if (!field.TryGetCurrentPattern(ValuePattern.Pattern, out var value))
                throw new BlockedException("FILENAME_VALUE_NOT_AVAILABLE");
            ((ValuePattern)value).SetValue(outputFile);
            return string.Equals(((ValuePattern)value).Current.Value, outputFile, StringComparison.OrdinalIgnoreCase) ? field : null;
        }, "FILENAME_NOT_CONFIRMED");
        token.ThrowIfCancellationRequested();
        EnsureDialog(p, main, dialog);
        Wait(p, timer, timeout, token, () =>
        {
            var save = Find(dialog, [ControlType.Button], "Save");
            if (save == null) return null;
            try { Activate(save); return save; }
            catch (ElementNotAvailableException)
            {
                CheckWindows(p, main, true, out var remaining);
                return remaining == null ? save : null;
            }
        }, "SAVE_BUTTON_NOT_FOUND");
        stage("Waiting for native serialization");
        var stagedFolder = Path.GetDirectoryName(Path.GetFullPath(stagedInput))!;
        var fallback = Path.Combine(stagedFolder, Path.GetFileNameWithoutExtension(stagedInput) + Path.GetExtension(outputFile));
        var saved = Wait(p,timer,timeout,token,() =>
        {
            var a = Main(p);
            if(a == null)
            {
                var pending = MainAny(p);
                if (pending != null) CheckWindows(p, pending, true, out _);
                return null;
            }
            if (!MainLike(a))
            {
                if (!IsLoadingSplash(a)) DismissOwnedDialog(p, a);
                return null;
            }
            CheckWindows(p, a, true, out var d);
            if (d != null) return null;
            bool expected = File.Exists(outputFile) && new FileInfo(outputFile).Length>0;
            bool adjacent = !string.Equals(Path.GetFullPath(fallback),Path.GetFullPath(outputFile),StringComparison.OrdinalIgnoreCase) &&
                File.Exists(fallback) && new FileInfo(fallback).Length>0;
            if (expected && adjacent) throw new BlockedException("AMBIGUOUS_OUTPUT_LOCATION");
            return expected ? outputFile : adjacent ? fallback : null;
        },"NATIVE_SAVE_NOT_CONFIRMED");
        // Two matching fingerprints plus no dialog, then graceful exit. Final validation occurs after exit.
        string? first = null;
        while (true)
        {
            token.ThrowIfCancellationRequested();
            if (p.HasExited) throw new BlockedException("DESKTOP_EXITED");
            var current = TryValidateOutput(saved, token);
            if (current != null && current == first) break;
            if (timer.Elapsed >= timeout) throw new BlockedException(first == null ? "OUTPUT_INVALID" : "OUTPUT_STILL_CHANGING");
            first = current;
            Thread.Sleep(800);
        }
        if (!string.Equals(Path.GetFullPath(saved),Path.GetFullPath(outputFile),StringComparison.OrdinalIgnoreCase))
        {
            if (!string.Equals(Path.GetFileNameWithoutExtension(saved),Path.GetFileNameWithoutExtension(outputFile),StringComparison.OrdinalIgnoreCase))
                throw new BlockedException("OUTPUT_NAME_MISMATCH");
        }
        main = Wait(p, timer, timeout, token, () =>
        {
            var a = Main(p);
            if (a == null)
            {
                var pending = MainAny(p);
                if (pending != null) CheckWindows(p, pending, false, out _);
                return null;
            }
            if (MainLike(a)) return a;
            if (!IsLoadingSplash(a)) DismissOwnedDialog(p, a);
            return null;
        }, "DESKTOP_WINDOW_LOST");
        CheckWindows(p, main, false, out _);
        stage("Saving native project");
        FlushNativeProject(p, main, saved, timer, timeout, token);
        CheckWindows(p, main, false, out _);
        stage("Closing owned Desktop");
        if(!p.CloseMainWindow()) throw new BlockedException("DESKTOP_CLOSE_NOT_AVAILABLE");
        while(!p.WaitForExit(400))
        {
            token.ThrowIfCancellationRequested();
            if(timer.Elapsed>=timeout) throw new BlockedException("DESKTOP_CLOSE_TIMEOUT");
            // A modal close prompt disables Main; still inspect the owned dialogs fail-closed.
            var a = MainAny(p) ?? main;
            if(a!=null) CheckWindows(p, a, false, out _);
        }
        // Some native versions write the first PBIP next to the staged PBIX; move only owned staging outputs.
        if (!string.Equals(Path.GetFullPath(saved),Path.GetFullPath(outputFile),StringComparison.OrdinalIgnoreCase))
            Relocate(saved, outputFile, token);
        // No force kill, no prompt dismissal, and no saving back to original.
    }
    static void Relocate(string saved, string outputFile, CancellationToken token)
    {
        var outputDir = Path.GetDirectoryName(Path.GetFullPath(outputFile))!;
        Directory.CreateDirectory(outputDir);
        if (saved.EndsWith(".pbip", StringComparison.OrdinalIgnoreCase))
        {
            var savedDir = Path.GetDirectoryName(Path.GetFullPath(saved))!;
            var stem = Path.GetFileNameWithoutExtension(saved);
            foreach (var suffix in new[] { ".Report", ".SemanticModel" })
            {
                var from = Path.Combine(savedDir, stem + suffix);
                if (!Directory.Exists(from)) continue;
                var to = Path.Combine(outputDir, stem + suffix);
                if (Directory.Exists(to) || File.Exists(to)) throw new IOException("OUTPUT_COLLISION");
                token.ThrowIfCancellationRequested();
                Directory.Move(from, to);
            }
            var ignore = Path.Combine(savedDir, ".gitignore");
            if (File.Exists(ignore))
            {
                var to = Path.Combine(outputDir, ".gitignore");
                if (!File.Exists(to)) File.Move(ignore, to);
            }
        }
        if (File.Exists(outputFile)) throw new IOException("OUTPUT_COLLISION");
        File.Move(saved, outputFile);
    }
}
