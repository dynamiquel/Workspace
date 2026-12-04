using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Workspace.Core.Logging;

namespace Workspace.ViewModels.Logging;

/// <summary>One log panel line. A running command's line is updated in place when it finishes.</summary>
public sealed partial class LogLineViewModel(P4LogEntry entry) : ViewModelBase
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TimeText), nameof(Text), nameof(StatusText), nameof(ErrorText), nameof(HasError),
                              nameof(IsError), nameof(IsRunning), nameof(IsCommand), nameof(IsToolOutput))]
    public partial P4LogEntry Entry { get; set; } = entry;

    public long Sequence => Entry.Sequence;

    public string TimeText => Entry.Time.ToLocalTime().ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture);

    public string Text => Entry.Text;

    public bool IsCommand => Entry.Kind == P4LogEntryKind.Command;

    /// <summary>Tool stdout/stderr lines are indented under the tool's status line.</summary>
    public bool IsToolOutput => Entry.Kind is P4LogEntryKind.ToolOutput or P4LogEntryKind.ToolError;

    public bool IsRunning => Entry.IsRunning;

    public bool IsError => Entry.IsError;

    public string? ErrorText => Entry.ErrorText;

    public bool HasError => !string.IsNullOrEmpty(Entry.ErrorText);

    /// <summary>"running...", or duration, record count and a non-zero exit code.</summary>
    public string StatusText
    {
        get
        {
            if (!IsCommand)
            {
                return "";
            }

            if (Entry.Duration is not { } duration)
            {
                return Entry.Records is { } live
                    ? string.Create(CultureInfo.InvariantCulture, $"running... {live} {(live == 1 ? "record" : "records")}")
                    : "running...";
            }

            var text = string.Create(CultureInfo.InvariantCulture, $"{(long)duration.TotalMilliseconds} ms");
            if (Entry.Records is { } records)
            {
                text += records == 1 ? ", 1 record" : string.Create(CultureInfo.InvariantCulture, $", {records} records");
            }

            if (Entry.ExitCode is { } exitCode and not 0)
            {
                text += string.Create(CultureInfo.InvariantCulture, $", exit {exitCode}");
            }

            return text;
        }
    }

    /// <summary>The line as plain text for Copy all.</summary>
    public string CopyText
    {
        get
        {
            var text = $"{TimeText}  {Text}";
            if (StatusText.Length > 0)
            {
                text += $"  ({StatusText})";
            }

            return HasError ? $"{text}  {ErrorText}" : text;
        }
    }
}
