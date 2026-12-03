using System.Collections.Concurrent;
using ThixBar.Core.Infrastructure;
using ThixBar.Core.Models;

namespace ThixBar.Core.Business;

/// <summary>A point of a widget's curves: the time and the number of each value, by its <see cref="ValueReading.Key"/>.</summary>
public sealed record HistoryPoint(DateTimeOffset Time, IReadOnlyDictionary<string, double> Numbers)
{
    /// <summary>A point of the first value ("0") and the second ("1") – samples and tests.</summary>
    public HistoryPoint(DateTimeOffset time, double? value, double? value2 = null)
        : this(time, Pairs(value, value2))
    {
    }

    /// <summary>The number of a value (null: none then).</summary>
    public double? this[string key] => Numbers.TryGetValue(key, out var number) ? number : null;

    public double? Value => this["0"];

    public double? Value2 => this["1"];

    /// <summary>The point of a reading: every value with a number, by its key.</summary>
    public static HistoryPoint Of(WidgetReading reading)
    {
        var numbers = new Dictionary<string, double>();
        foreach (var value in reading.Values)
        {
            if (value.Number is { } number)
            {
                numbers.TryAdd(value.Key, number);
            }
        }

        return new HistoryPoint(reading.Time, numbers);
    }

    private static Dictionary<string, double> Pairs(double? value, double? value2)
    {
        var numbers = new Dictionary<string, double>();
        if (value is { } first)
        {
            numbers["0"] = first;
        }

        if (value2 is { } second)
        {
            numbers["1"] = second;
        }

        return numbers;
    }
}

/// <summary>A new reading of a widget, with the status it had before (the app tells when a widget turns red).</summary>
public sealed record ReadingChange(Widget Widget, WidgetReading Reading, WidgetStatus Previous);

/// <summary>
/// Keeps the widgets of this computer up to date: one loop per shown widget reads its values every interval (at once on "Aktualisieren"), keeps
/// the last reading and a curve of the last <see cref="HistoryLength"/> values, and tells the bar (<see cref="ReadingChanged"/>). Widgets that
/// change (here or from the cloud), are hidden, paused or deleted are followed at once (<see cref="WidgetsChanged"/>). One read of a widget at a
/// time; a slow source never holds up another widget. "Pausieren" stops reading everything until "Fortsetzen".
/// </summary>
public static class WidgetEngine
{
    public const int HistoryLength = 120;

    private static readonly object Gate = new();
    private static readonly ConcurrentDictionary<Guid, Runner> Runners = new();
    private static readonly ConcurrentDictionary<Guid, WidgetReading> Readings = new();
    private static readonly ConcurrentDictionary<Guid, List<HistoryPoint>> Histories = new();
    private static IReadOnlyList<Widget> _shown = [];
    private static bool _isRunning;
    private static bool _isPaused;

    /// <summary>A widget has a new reading (any thread).</summary>
    public static event EventHandler<ReadingChange>? ReadingChanged;

    /// <summary>The widgets of the bar changed: added, removed, reordered, a new look (any thread).</summary>
    public static event EventHandler? WidgetsChanged;

    /// <summary>Paused or resumed (any thread).</summary>
    public static event EventHandler<bool>? PausedChanged;

    /// <summary>The widgets this computer shows, in the order of the bar.</summary>
    public static IReadOnlyList<Widget> Widgets => _shown;

    public static bool IsRunning => _isRunning;

    public static bool IsPaused => _isPaused;

    public static WidgetReading? ReadingOf(Guid id) => Readings.TryGetValue(id, out var reading) ? reading : null;

    public static IReadOnlyList<HistoryPoint> HistoryOf(Guid id)
    {
        if (!Histories.TryGetValue(id, out var history))
        {
            return [];
        }

        lock (history)
        {
            return history.ToList();
        }
    }

    /// <summary>Starts reading (app start); follows every change of the widgets, data sources and settings from then on.</summary>
    public static void Start()
    {
        lock (Gate)
        {
            if (_isRunning)
            {
                return;
            }

            _isRunning = true;
        }

        DataEvents.Changed += OnDataChanged;
        SettingsService.Changed += OnSettingsChanged;
        Reconcile(restart: null);
    }

    public static void Stop()
    {
        lock (Gate)
        {
            if (!_isRunning)
            {
                return;
            }

            _isRunning = false;
        }

        DataEvents.Changed -= OnDataChanged;
        SettingsService.Changed -= OnSettingsChanged;
        foreach (var id in Runners.Keys.ToList())
        {
            if (Runners.TryRemove(id, out var runner))
            {
                runner.Stop();
            }
        }
    }

    /// <summary>Stops reading every widget (the values stay as they were) – or goes on.</summary>
    public static void SetPaused(bool paused)
    {
        if (_isPaused == paused)
        {
            return;
        }

        _isPaused = paused;
        foreach (var runner in Runners.Values)
        {
            runner.Kick();
        }

        PausedChanged?.Invoke(null, paused);
    }

    /// <summary>Reads a widget again at once (also while paused); completes when the reading is there.</summary>
    public static async Task RefreshAsync(Guid id)
    {
        if (Runners.TryGetValue(id, out var runner))
        {
            await runner.ReadNowAsync();
            return;
        }

        if (WidgetService.Get(id) is { } widget)
        {
            Store(widget, await ReadOnceAsync(widget));
        }
    }

    public static void RefreshAll()
    {
        foreach (var runner in Runners.Values)
        {
            _ = runner.ReadNowAsync();
        }
    }

    /// <summary>
    /// Reads a widget once without keeping anything (the form's "Jetzt testen" and live preview, the tests). A failing source is a reading with
    /// status Error and the reason – never an exception.
    /// </summary>
    public static async Task<WidgetReading> ReadOnceAsync(Widget widget, CancellationToken cancellationToken = default)
    {
        try
        {
            var results = await WidgetSources.ReadAsync(widget, cancellationToken);
            return WidgetFormat.Compose(widget, results, AppClock.UtcNow);
        }
        catch (SourceException exception)
        {
            return WidgetFormat.Failed(widget, exception.Message, AppClock.UtcNow);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception
                                              or FormatException or System.Text.Json.JsonException or KeyNotFoundException)
        {
            Log.Warning($"Widget {widget.Id} failed: {exception.GetType().Name}: {exception.Message}");
            return WidgetFormat.Failed(widget, exception.Message, AppClock.UtcNow);
        }
    }

    /// <summary>
    /// "Jetzt testen" of the widget form: checks the input (a BusinessException names the field) and reads its values once – a script as the
    /// person is writing it runs without the trust of a saved widget. Returns the reading and what the sources answered (null when it failed),
    /// so the form can show the look again without asking the sources.
    /// </summary>
    public static async Task<(WidgetReading Reading, IReadOnlyList<ValueResult>? Results)> TestAsync(WidgetInput input, Guid? id, CancellationToken cancellationToken = default)
    {
        var widget = WidgetService.Preview(input, id);
        try
        {
            var results = await WidgetSources.ReadAsync(widget, cancellationToken, codeWrittenHere: true);
            return (WidgetFormat.Compose(widget, results, AppClock.UtcNow), results);
        }
        catch (SourceException exception)
        {
            return (WidgetFormat.Failed(widget, exception.Message, AppClock.UtcNow), null);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception
                                              or FormatException or System.Text.Json.JsonException or KeyNotFoundException)
        {
            return (WidgetFormat.Failed(widget, exception.Message, AppClock.UtcNow), null);
        }
    }

    /// <summary>Snapshots, self test and tests: readings and curves without any source (the engine does not run).</summary>
    internal static void UseReadings(IReadOnlyList<Widget> widgets, IEnumerable<WidgetReading> readings, IReadOnlyDictionary<Guid, IReadOnlyList<HistoryPoint>> histories)
    {
        _shown = widgets;
        Readings.Clear();
        Histories.Clear();
        foreach (var reading in readings)
        {
            Readings[reading.WidgetId] = reading;
        }

        foreach (var (id, points) in histories)
        {
            Histories[id] = points.ToList();
        }

        WidgetsChanged?.Invoke(null, EventArgs.Empty);
    }

    /// <summary>Tests: forget everything (between tests).</summary>
    internal static void ResetForTests()
    {
        Stop();
        _shown = [];
        _isPaused = false;
        Readings.Clear();
        Histories.Clear();
    }

    private static void OnDataChanged(object? sender, DataChange change)
    {
        Reconcile(change.Kind == EntityKind.Connection ? change.Id : null);
    }

    private static void OnSettingsChanged(object? sender, AppSettings settings) => Reconcile(restart: null);

    /// <summary>
    /// Brings the loops in line with the widgets this computer shows: new ones start, gone ones stop, changed ones start again (also those
    /// reading from a data source that changed). Tells the bar when its widgets changed.
    /// </summary>
    private static void Reconcile(Guid? restart)
    {
        if (!_isRunning)
        {
            return;
        }

        IReadOnlyList<Widget> shown;
        bool changed;
        lock (Gate)
        {
            shown = WidgetService.Shown();
            var ids = shown.Select(widget => widget.Id).ToHashSet();
            foreach (var (id, runner) in Runners.ToList())
            {
                if (!ids.Contains(id))
                {
                    Runners.TryRemove(id, out _);
                    runner.Stop();
                    Readings.TryRemove(id, out _);
                    Histories.TryRemove(id, out _);
                }
            }

            foreach (var widget in shown)
            {
                var usesChangedSource = restart is { } connection && WidgetService.UsesConnection(widget, connection);
                if (Runners.TryGetValue(widget.Id, out var runner) && runner.Widget.UpdateDate == widget.UpdateDate && !usesChangedSource)
                {
                    continue;
                }

                runner?.Stop();
                if (runner is not null && !SameSource(runner.Widget, widget))
                {
                    Histories.TryRemove(widget.Id, out _);
                }

                var next = new Runner(widget);
                Runners[widget.Id] = next;
                next.Start();
            }

            changed = !_shown.Select(Key).SequenceEqual(shown.Select(Key));
            _shown = shown;
        }

        if (changed)
        {
            WidgetsChanged?.Invoke(null, EventArgs.Empty);
        }
    }

    /// <summary>The curve stays when only the look or the interval changed.</summary>
    private static bool SameSource(Widget before, Widget after) => SourceKey(before) == SourceKey(after);

    private static (Guid, DateTimeOffset) Key(Widget widget) => (widget.Id, widget.UpdateDate);

    /// <summary>The source of a widget as JSON (its lists compare by content, not by reference).</summary>
    private static string SourceKey(Widget widget) => System.Text.Json.JsonSerializer.Serialize(widget.Values.Select(value => value with { Label = "", Look = new ValueLook() }).ToList());

    private static void Store(Widget widget, WidgetReading reading)
    {
        var previous = ReadingOf(widget.Id)?.Status ?? WidgetStatus.Unknown;
        Readings[widget.Id] = reading;
        if (reading.Status != WidgetStatus.Error && reading.Values.Any(value => value.Number is not null))
        {
            var history = Histories.GetOrAdd(widget.Id, _ => []);
            lock (history)
            {
                history.Add(HistoryPoint.Of(reading));
                if (history.Count > HistoryLength)
                {
                    history.RemoveRange(0, history.Count - HistoryLength);
                }
            }
        }

        ReadingChanged?.Invoke(null, new ReadingChange(widget, reading, previous));
    }

    /// <summary>The loop of one widget.</summary>
    private sealed class Runner(Widget widget)
    {
        private readonly CancellationTokenSource _stop = new();
        private readonly SemaphoreSlim _reading = new(1, 1);
        private TaskCompletionSource _wake = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Widget Widget { get; } = widget;

        public void Start() => _ = Task.Run(LoopAsync);

        public void Stop()
        {
            _stop.Cancel();
            Kick();
        }

        /// <summary>Ends the wait at once (pause / resume, a new reading asked for).</summary>
        public void Kick() => _wake.TrySetResult();

        public async Task ReadNowAsync()
        {
            if (_stop.IsCancellationRequested)
            {
                return;
            }

            await ReadAsync();
        }

        private async Task LoopAsync()
        {
            var token = _stop.Token;
            while (!token.IsCancellationRequested)
            {
                if (!_isPaused)
                {
                    await ReadAsync();
                }

                var wake = _wake = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var delay = _isPaused ? Timeout.InfiniteTimeSpan : TimeSpan.FromSeconds(Math.Max(WidgetService.MinIntervalSeconds, Widget.IntervalSeconds));
                try
                {
                    await Task.WhenAny(wake.Task, Task.Delay(delay, token));
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        }

        private async Task ReadAsync()
        {
            await _reading.WaitAsync();
            try
            {
                if (_stop.IsCancellationRequested)
                {
                    return;
                }

                var reading = await ReadOnceAsync(Widget, _stop.Token);
                if (!_stop.IsCancellationRequested)
                {
                    Store(Widget, reading);
                }
            }
            catch (OperationCanceledException)
            {
                // stopped while reading
            }
            finally
            {
                _reading.Release();
            }
        }
    }
}
