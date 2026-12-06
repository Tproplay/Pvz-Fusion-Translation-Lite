using System.Collections.Concurrent;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text;
using System.Windows;
using System.Windows.Data;
using System.Windows.Threading;
using PvzFusionLocalizer.Helpers;
using PvzFusionLocalizer.Models;

namespace PvzFusionLocalizer.ViewModels;

public sealed class BuildLogViewModel : INotifyPropertyChanged
{
    public const int TrimThreshold = 55_000;
    public const int TrimDropCount = 5_000;

    private readonly ConcurrentQueue<LogLine> _pending = new();
    private readonly DispatcherTimer? _flushTimer;
    private bool _showInfo = true;
    private bool _showWarnings = true;
    private bool _showErrors = true;
    private int _errorCount;
    private int _warningCount;
    private int _infoCount;

    public BuildLogViewModel()
    {
        Lines = new BulkObservableCollection<LogLine>();
        View = CollectionViewSource.GetDefaultView(Lines);
        View.Filter = FilterLine;

        if (Application.Current?.Dispatcher != null)
        {
            _flushTimer = new DispatcherTimer(DispatcherPriority.Background, Application.Current.Dispatcher)
            {
                Interval = TimeSpan.FromMilliseconds(100)
            };
            _flushTimer.Tick += (_, _) => FlushPending();
        }
    }

    public BulkObservableCollection<LogLine> Lines { get; }
    public ICollectionView View { get; }

    public bool ShowInfo
    {
        get => _showInfo;
        set
        {
            if (_showInfo == value) return;
            _showInfo = value;
            OnPropertyChanged();
            View.Refresh();
        }
    }

    public bool ShowWarnings
    {
        get => _showWarnings;
        set
        {
            if (_showWarnings == value) return;
            _showWarnings = value;
            OnPropertyChanged();
            View.Refresh();
        }
    }

    public bool ShowErrors
    {
        get => _showErrors;
        set
        {
            if (_showErrors == value) return;
            _showErrors = value;
            OnPropertyChanged();
            View.Refresh();
        }
    }

    public int ErrorCount
    {
        get => _errorCount;
        private set
        {
            if (_errorCount == value) return;
            _errorCount = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CountsSummary));
        }
    }

    public int WarningCount
    {
        get => _warningCount;
        private set
        {
            if (_warningCount == value) return;
            _warningCount = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CountsSummary));
        }
    }

    public int InfoCount
    {
        get => _infoCount;
        private set
        {
            if (_infoCount == value) return;
            _infoCount = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CountsSummary));
        }
    }

    public bool HasLines => Lines.Count > 0;

    public string CountsSummary =>
        $"{TextFormatHelper.Plural(ErrorCount, "error")} · {TextFormatHelper.Plural(WarningCount, "warning")} · {InfoCount:N0} info";

    public void AppendRaw(string text, bool isStdErr = false)
    {
        var level = LogLevelClassifier.Classify(text, isStdErr);
        Append(level, text);
    }

    public void Append(LogLevel level, string text)
    {
        _pending.Enqueue(new LogLine(DateTime.Now, level, text));
        if (_flushTimer == null)
        {
            FlushPending();
            return;
        }

        if (!_flushTimer.IsEnabled)
        {
            Application.Current?.Dispatcher.InvokeAsync(() =>
            {
                if (!_flushTimer.IsEnabled) _flushTimer.Start();
            });
        }
    }

    public void FlushPending()
    {
        _flushTimer?.Stop();
        if (_pending.IsEmpty) return;

        var batch = new List<LogLine>();
        while (_pending.TryDequeue(out var item))
        {
            batch.Add(item);
        }
        if (batch.Count == 0) return;

        int dErr = 0, dWarn = 0, dInfo = 0;
        foreach (var item in batch)
        {
            if (item.Level == LogLevel.Error) dErr++;
            else if (item.Level == LogLevel.Warning) dWarn++;
            else dInfo++;
        }

        bool wasEmpty = Lines.Count == 0;
        if (Lines.Count + batch.Count > TrimThreshold)
        {
            int drop = Math.Min(Lines.Count, TrimDropCount);
            for (int i = 0; i < drop; i++)
            {
                var old = Lines[i];
                if (old.Level == LogLevel.Error) dErr--;
                else if (old.Level == LogLevel.Warning) dWarn--;
                else dInfo--;
            }

            var retained = new List<LogLine>(Lines.Count - drop + batch.Count);
            for (int i = drop; i < Lines.Count; i++)
            {
                retained.Add(Lines[i]);
            }
            retained.AddRange(batch);
            Lines.ReplaceAll(retained);
        }
        else
        {
            Lines.AddRange(batch);
        }

        ErrorCount = Math.Max(0, ErrorCount + dErr);
        WarningCount = Math.Max(0, WarningCount + dWarn);
        InfoCount = Math.Max(0, InfoCount + dInfo);

        if (wasEmpty && Lines.Count > 0)
        {
            OnPropertyChanged(nameof(HasLines));
        }
    }

    public void Clear()
    {
        _flushTimer?.Stop();
        while (_pending.TryDequeue(out _)) { }
        Lines.Clear();
        ErrorCount = 0;
        WarningCount = 0;
        InfoCount = 0;
        OnPropertyChanged(nameof(HasLines));
    }

    public string GetVisibleText()
    {
        FlushPending();
        var sb = new StringBuilder();
        foreach (var item in View)
        {
            if (item is LogLine line)
            {
                sb.AppendLine(line.Text);
            }
        }
        return sb.ToString();
    }

    private bool FilterLine(object obj)
    {
        if (obj is not LogLine line) return false;
        return line.Level switch
        {
            LogLevel.Error => ShowErrors,
            LogLevel.Warning => ShowWarnings,
            _ => ShowInfo
        };
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
