using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Converter.Core;
using Converter.Windows;
using Microsoft.Win32;

namespace Converter.Gui;

internal enum UiTone
{
    Ready,
    Running,
    Success,
    Warning,
    Danger
}

public partial class MainWindow : Window
{
    CancellationTokenSource? cts;
    bool hadRun;

    static SolidColorBrush Brush(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }

    static readonly (SolidColorBrush Text, SolidColorBrush Dot, SolidColorBrush Bg, SolidColorBrush Border) ReadyPalette =
        (Brush("#475569"), Brush("#64748B"), Brush("#EEF2F7"), Brush("#DDE4EE"));
    static readonly (SolidColorBrush Text, SolidColorBrush Dot, SolidColorBrush Bg, SolidColorBrush Border) RunningPalette =
        (Brush("#0B5CAB"), Brush("#0F6CBD"), Brush("#E8F2FD"), Brush("#BBD8F7"));
    static readonly (SolidColorBrush Text, SolidColorBrush Dot, SolidColorBrush Bg, SolidColorBrush Border) SuccessPalette =
        (Brush("#0B6B3A"), Brush("#107C41"), Brush("#E7F5EC"), Brush("#B8E0C6"));
    static readonly (SolidColorBrush Text, SolidColorBrush Dot, SolidColorBrush Bg, SolidColorBrush Border) WarningPalette =
        (Brush("#8A5A00"), Brush("#D99A00"), Brush("#FFF5DB"), Brush("#F0D699"));
    static readonly (SolidColorBrush Text, SolidColorBrush Dot, SolidColorBrush Bg, SolidColorBrush Border) DangerPalette =
        (Brush("#A4261D"), Brush("#C42B1C"), Brush("#FDECEA"), Brush("#F2C0BA"));

    static readonly SolidColorBrush LogDefault = Brush("#D6E2F0");
    static readonly SolidColorBrush LogInfo = Brush("#7CC4FF");
    static readonly SolidColorBrush LogSuccess = Brush("#6EE7A8");
    static readonly SolidColorBrush LogWarning = Brush("#F6C85F");
    static readonly SolidColorBrush LogDanger = Brush("#FF8A80");

    static readonly HashSet<string> FinalStages = new(StringComparer.Ordinal)
    {
        "Completed", "Skipped", "Failed", "Blocked", "Cancelled", "Pending"
    };

    public MainWindow()
    {
        InitializeComponent();

        var workArea = SystemParameters.WorkArea;
        Width = Math.Min(Width, Math.Max(MinWidth, workArea.Width - 32));
        Height = Math.Min(Height, Math.Max(MinHeight, workArea.Height - 32));

        LogBox.Document.FontFamily = new FontFamily("Consolas");
        LogBox.Document.FontSize = 12;
        LogBox.Document.PagePadding = new Thickness(0);
        LogBox.Document.TextAlignment = TextAlignment.Left;

        DirectionPbix.Checked += (_, _) => UpdateDirectionUi();
        DirectionPbip.Checked += (_, _) => UpdateDirectionUi();
        FileButton.Click += (_, _) => PickFile();
        SourceFolderButton.Click += (_, _) => PickSourceFolder();
        BrowseButton.Click += (_, _) => PickDestinationFolder();
        StartButton.Click += (_, _) => Start();
        CancelButton.Click += (_, _) => RequestCancel();
        OpenDestinationButton.Click += (_, _) => OpenDestination();
        Closing += OnWindowClosing;
        TimeoutBox.PreviewTextInput += OnTimeoutPreviewTextInput;
        DataObject.AddPastingHandler(TimeoutBox, OnTimeoutPaste);
        Loaded += (_, _) =>
        {
            UpdateDirectionUi();
            UpdateOpenDestination();
            SourceBox.Focus();
        };

        ClearLog();
        UpdateDirectionUi();
        SetStatus("Ready", UiTone.Ready, "Configure a conversion to begin.");
    }

    void UpdateDirectionUi()
    {
        var toPbip = DirectionPbix.IsChecked == true;
        SourceBox.Tag = toPbip ? "Select a .pbix file or folder…" : "Select a .pbip file or folder…";
        SourceHint.Text = toPbip ? "PBIX file or folder" : "PBIP file or folder";
        FileButton.ToolTip = toPbip ? "Select a single .pbix file" : "Select a single .pbip file";
        SourceFolderButton.ToolTip = toPbip
            ? "Select a folder containing .pbix files"
            : "Select a folder containing .pbip files";
    }

    void PickFile()
    {
        var toPbip = DirectionPbix.IsChecked == true;
        var dialog = new OpenFileDialog
        {
            Title = toPbip ? "Select a PBIX file" : "Select a PBIP file",
            Filter = toPbip ? "Power BI report (*.pbix)|*.pbix" : "Power BI project (*.pbip)|*.pbip",
            CheckFileExists = true,
            Multiselect = false
        };
        if (dialog.ShowDialog(this) == true) SourceBox.Text = dialog.FileName;
    }

    void PickSourceFolder()
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Select the source folder",
            Multiselect = false
        };
        if (dialog.ShowDialog(this) == true) SourceBox.Text = dialog.FolderName;
    }

    void PickDestinationFolder()
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Select the destination folder",
            Multiselect = false
        };
        if (dialog.ShowDialog(this) == true) DestinationBox.Text = dialog.FolderName;
    }

    void OnTimeoutPreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        e.Handled = e.Text.Any(c => !char.IsDigit(c));
    }

    void OnTimeoutPaste(object sender, DataObjectPastingEventArgs e)
    {
        if (!e.DataObject.GetDataPresent(DataFormats.UnicodeText))
        {
            e.CancelCommand();
            return;
        }
        var text = e.DataObject.GetData(DataFormats.UnicodeText) as string ?? "";
        if (text.Length == 0 || text.Any(c => !char.IsDigit(c))) e.CancelCommand();
    }

    void Start()
    {
        if (cts != null) return;

        var src = SourceBox.Text.Trim();
        var dest = DestinationBox.Text.Trim();
        if (src.Length == 0)
        {
            DialogWindow.ShowNotice(this, "Check your settings",
                "Choose a source PBIX/PBIP file or folder.", DialogKind.Info);
            SourceBox.Focus();
            return;
        }
        if (dest.Length == 0)
        {
            DialogWindow.ShowNotice(this, "Check your settings",
                "Choose a destination folder outside the source folder.", DialogKind.Info);
            DestinationBox.Focus();
            return;
        }
        if (!int.TryParse(TimeoutBox.Text.Trim(), out var timeout) || timeout < 1 || timeout > 120)
        {
            DialogWindow.ShowNotice(this, "Check your settings",
                "Enter a timeout per file between 1 and 120 minutes.", DialogKind.Info);
            TimeoutBox.Focus();
            TimeoutBox.SelectAll();
            return;
        }

        var direction = DirectionPbix.IsChecked == true ? Direction.PbixToPbip : Direction.PbipToPbix;
        var request = new Request(src, dest, direction,
            RecursiveToggle.IsChecked == true, SkipToggle.IsChecked == true, timeout);

        int count;
        try
        {
            count = ProjectFiles.Discover(request).Count;
        }
        catch (Exception e)
        {
            DialogWindow.ShowNotice(this, "Cannot use these settings", Engine.ErrorCode(e), DialogKind.Error);
            return;
        }
        if (count == 0)
        {
            DialogWindow.ShowNotice(this, "No matching files",
                "No matching files. Choose a different source or conversion direction.", DialogKind.Info);
            return;
        }

        var noun = count == 1 ? "file" : "files";
        var directionLabel = direction == Direction.PbixToPbip ? "PBIX → PBIP" : "PBIP → PBIX";
        var confirmed = DialogWindow.ShowConfirm(this, "Confirm conversion",
            $"Convert {count} {noun} ({directionLabel})?\n\n" +
            "Power BI Desktop may open live sources while converting. " +
            "Local staging copies and converted output can contain sensitive report or cached data.\n\nContinue?",
            "Start conversion", "Cancel", DialogKind.Warning);
        if (!confirmed) return;

        cts = new CancellationTokenSource();
        var token = cts.Token;
        hadRun = true;
        SetBusy(true);
        ClearLog();
        SetProgress(0, count);
        StageText.Text = "Preparing conversion…";
        SetStatus("Running", UiTone.Running,
            "Conversion in progress. Do not interact with Power BI Desktop.");
        UpdateOpenDestination();
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => MainScroll.ScrollToEnd()));

        var thread = new Thread(() =>
        {
            try
            {
                using var native = new NativeDesktop();
                var result = new Engine(native).Run(request, u => Dispatcher.Invoke(() => OnProgress(u)), token);
                Dispatcher.Invoke(() => OnCompleted(result));
            }
            catch (Exception e)
            {
                Dispatcher.Invoke(() => OnFailed(e));
            }
            finally
            {
                Dispatcher.Invoke(FinishRun);
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
    }

    void RequestCancel()
    {
        if (cts == null) return;
        cts.Cancel();
        CancelButton.IsEnabled = false;
        AppendLog("Cancellation requested; resolve any blocked Desktop window manually.", LogWarning);
        StageText.Text = "Cancellation requested — waiting for the worker to return.";
        SetStatus("Cancelling", UiTone.Warning,
            "Cooperative cancellation requested. Do not interact with Power BI Desktop.");
    }

    void OpenDestination()
    {
        var dest = DestinationBox.Text.Trim();
        if (dest.Length == 0 || !Directory.Exists(dest)) return;
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{dest}\"") { UseShellExecute = true });
        }
        catch
        {
            // Opening Explorer is a convenience action; never let it affect conversion state.
        }
    }

    void UpdateOpenDestination()
    {
        var dest = DestinationBox.Text.Trim();
        OpenDestinationButton.Visibility = cts == null && hadRun && dest.Length > 0 && Directory.Exists(dest)
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    void SetBusy(bool busy)
    {
        FormPanel.IsEnabled = !busy;
        StartButton.IsEnabled = !busy;
        CancelButton.IsEnabled = busy;
    }

    void SetProgress(double value, double max)
    {
        ProgressBar.Maximum = Math.Max(1, max);
        ProgressBar.Value = Math.Clamp(value, 0, ProgressBar.Maximum);
        var pct = (int)Math.Round(100 * ProgressBar.Value / ProgressBar.Maximum);
        ProgressPercentText.Text = $"{pct}%";
    }

    void OnProgress(Update u)
    {
        var final = FinalStages.Contains(u.Stage);
        SetProgress(final ? u.Index : u.Index - 1, u.Total);
        var codeSuffix = string.IsNullOrEmpty(u.Code) ? "" : $"  ·  {u.Code}";
        StageText.Text = final
            ? $"{u.File} — {u.Stage}{codeSuffix}"
            : $"{u.File} — {u.Stage}";
        var line = $"{u.Index}/{u.Total} {u.File}: {u.Stage}" +
                   (string.IsNullOrEmpty(u.Code) ? "" : " " + u.Code);
        AppendLog(line, LogColorFor(u.Stage));
    }

    void OnCompleted(Result result)
    {
        var completed = result.Entries.Count(x => x.Status == Status.Completed);
        var skipped = result.Entries.Count(x => x.Status == Status.Skipped);
        SetProgress(completed + skipped, result.Entries.Count);
        var line = $"Finished: {completed} completed, {skipped} skipped. Exit {result.ExitCode}. " +
                   "See destination/.pbi-converter/history.json.";

        switch (result.ExitCode)
        {
            case 0:
                AppendLog(line, LogSuccess);
                StageText.Text = $"{completed} completed  ·  {skipped} skipped";
                SetStatus("Completed", UiTone.Success, "All files completed or skipped.");
                break;
            case 2:
                AppendLog(line, LogWarning);
                StageText.Text = "Completed with issues — review the activity log.";
                SetStatus("Completed with issues", UiTone.Warning,
                    "Some items failed or were blocked. Review the activity log.");
                break;
            case 4:
                AppendLog(line, LogWarning);
                StageText.Text = "Cancelled";
                SetStatus("Cancelled", UiTone.Warning, "Conversion was cancelled.");
                break;
            default:
                AppendLog(line, LogDanger);
                StageText.Text = "Stopped — review the activity log.";
                SetStatus("Stopped", UiTone.Danger,
                    "The batch stopped. Review the activity log and any retained staging.");
                break;
        }
        foreach (var item in result.Entries.Where(x => !string.IsNullOrWhiteSpace(x.StagingPath)))
            AppendLog($"Retained staging for manual review: {item.StagingPath}", LogWarning);
    }

    void OnFailed(Exception e)
    {
        var detail = Engine.ErrorCode(e);
        AppendLog("Stopped: " + detail, LogDanger);
        StageText.Text = "Stopped — review the activity log.";
        SetStatus("Stopped", UiTone.Danger,
            "The batch stopped. Review the activity log and any retained staging.");
    }

    void FinishRun()
    {
        cts?.Dispose();
        cts = null;
        SetBusy(false);
        UpdateOpenDestination();
    }

    void ClearLog()
    {
        LogBox.Document.Blocks.Clear();
        LogPlaceholder.Visibility = Visibility.Visible;
    }

    void AppendLog(string text, SolidColorBrush color)
    {
        LogPlaceholder.Visibility = Visibility.Collapsed;
        var paragraph = new Paragraph(new Run(text) { Foreground = color })
        {
            Margin = new Thickness(0, 0, 0, 2),
            LineHeight = 17
        };
        LogBox.Document.Blocks.Add(paragraph);
        while (LogBox.Document.Blocks.Count > 2000)
        {
            var first = LogBox.Document.Blocks.FirstBlock;
            if (first == null) break;
            LogBox.Document.Blocks.Remove(first);
        }
        LogBox.ScrollToEnd();
    }

    static SolidColorBrush LogColorFor(string stage) => stage switch
    {
        "Completed" => LogSuccess,
        "Skipped" => LogInfo,
        "Failed" or "Blocked" => LogDanger,
        "Cancelled" or "Pending" => LogWarning,
        _ => LogDefault
    };

    void SetStatus(string text, UiTone tone, string hint)
    {
        var palette = tone switch
        {
            UiTone.Running => RunningPalette,
            UiTone.Success => SuccessPalette,
            UiTone.Warning => WarningPalette,
            UiTone.Danger => DangerPalette,
            _ => ReadyPalette
        };
        StatusText.Text = text;
        StatusText.Foreground = palette.Text;
        StatusDot.Fill = palette.Dot;
        StatusBadge.Background = palette.Bg;
        StatusBadge.BorderBrush = palette.Border;
        FooterStatus.Text = text;
        FooterStatus.Foreground = palette.Text;
        FooterHint.Text = hint;
        FooterDot.Fill = palette.Dot;
    }

    void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        if (cts == null) return;
        e.Cancel = true;
        DialogWindow.ShowNotice(this, "Conversion in progress",
            "Cancel the conversion and wait for the worker to return before closing this window.",
            DialogKind.Warning);
    }
}
