using Microsoft.Extensions.Logging;
using TercerTiempo.Application.Abstractions.Videos;
using TercerTiempo.Application.Videos.Analysis;

namespace TercerTiempo.Infrastructure.Videos.AnalysisWorker;

// Lo que cuenta el analizador va al servidor desde aquí, sin que el analizador espere a la red: se apunta y un bucle manda
// un aviso cada pocos segundos (avance, estado en directo, líneas nuevas del registro), que además renueva el alquiler. La
// respuesta dice qué hacer: seguir, pausar (se le pasa al analizador) o parar (cancelado en la app, vídeo borrado o ya no
// es de este trabajador). Una línea del registro o un cambio de etapa o de pausa sale enseguida.
internal sealed class JobReporter : IAsyncDisposable
{
    private readonly IAnalyzerApi _api;
    private readonly AnalyzerJob _job;
    private readonly VideoAnalysisControl _control;
    private readonly AnalysisWorkerTimings _timings;
    private readonly TimeProvider _clock;
    private readonly ILogger _logger;
    private readonly Lock _lock = new();
    private readonly List<string> _log = [];
    private readonly CancellationTokenSource _stopped = new();
    private readonly CancellationTokenSource _loopStop = new();
    private readonly SemaphoreSlim _sending = new(1, 1);
    private TaskCompletionSource _wake = NewSignal();
    private Task _loop = Task.CompletedTask;
    private int _percent;
    private VideoAnalysisLive? _live;
    private bool _progressPending;
    private bool _urgent;
    private DateTimeOffset _lastProgress = DateTimeOffset.MinValue;
    private DateTimeOffset _lastSent = DateTimeOffset.MinValue;
    private bool _failing;

    public JobReporter(IAnalyzerApi api, AnalyzerJob job, VideoAnalysisControl control, AnalysisWorkerTimings timings, TimeProvider clock, ILogger logger)
    {
        _api = api;
        _job = job;
        _control = control;
        _timings = timings;
        _clock = clock;
        _logger = logger;
    }

    // El servidor ha dicho que se pare: no hay que devolver nada.
    public CancellationToken Stopped => _stopped.Token;

    public void Start() => _loop = Task.Run(() => LoopAsync(_loopStop.Token));

    // Lo que cuenta el analizador (IVideoAnalyzer espera a cada aviso: aquí solo se apunta).
    public Task OnUpdateAsync(VideoAnalysisUpdate update, CancellationToken cancellationToken)
    {
        var urgent = false;
        lock (_lock)
        {
            if (update.Percent is { } percent && percent > _percent)
            {
                _percent = Math.Clamp(percent, 0, 100);
                _progressPending = true;
            }
            if (update.Live is { } live)
            {
                urgent = live.Stage != _live?.Stage || live.Paused != _live?.Paused;
                _live = live;
                _progressPending = true;
            }
            if (!string.IsNullOrWhiteSpace(update.Log))
            {
                _log.Add(update.Log);
                urgent = true;
            }
            _urgent |= urgent;
        }
        if (urgent) Wake();
        return Task.CompletedTask;
    }

    // Una línea del propio trabajador para el registro del análisis (la descarga del vídeo, por ejemplo).
    public void Log(string line) => OnUpdateAsync(new VideoAnalysisUpdate(Log: line), CancellationToken.None);

    // Antes de entregar el resultado: para el bucle y manda lo que quede (las últimas líneas del registro).
    public async Task FlushAsync(CancellationToken cancellationToken)
    {
        await StopLoopAsync();
        await SendAsync(final: true, cancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        await StopLoopAsync();
        _stopped.Dispose();
        _loopStop.Dispose();
        _sending.Dispose();
    }

    private async Task StopLoopAsync()
    {
        if (!_loopStop.IsCancellationRequested) await _loopStop.CancelAsync();
        await _loop;
    }

    private async Task LoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (true)
            {
                await WaitAsync(_timings.Control, cancellationToken);
                var gap = _timings.MinReportGap - (_clock.GetUtcNow() - _lastSent);
                if (gap > TimeSpan.Zero) await Task.Delay(gap, _clock, cancellationToken);
                await SendAsync(final: false, cancellationToken);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Terminó el análisis.
        }
    }

    // Un aviso (o, al final, los que hagan falta para vaciar el registro: van como mucho 20 líneas en cada uno). Si no llega,
    // lo apuntado se queda para el siguiente.
    private async Task SendAsync(bool final, CancellationToken cancellationToken)
    {
        await _sending.WaitAsync(cancellationToken);
        try
        {
            while (true)
            {
                var now = _clock.GetUtcNow();
                AnalyzerReport report;
                int lines;
                bool withProgress;
                lock (_lock)
                {
                    withProgress = _progressPending && (final || _urgent || now - _lastProgress >= _timings.Progress);
                    var log = _log.Take(AnalyzerProtocol.MaxLogLines).ToList();
                    lines = log.Count;
                    report = new AnalyzerReport(withProgress ? _percent : null, withProgress ? _live : null, log.Count > 0 ? log : null);
                    _urgent = false;
                }

                var command = await _api.ReportAsync(_job.AnalysisId, report, cancellationToken);
                lock (_lock)
                {
                    _log.RemoveRange(0, Math.Min(lines, _log.Count));
                    if (withProgress)
                    {
                        _progressPending = false;
                        _lastProgress = now;
                    }
                    _lastSent = _clock.GetUtcNow();
                }
                if (_failing) _logger.LogInformation("Vídeo {Video}: vuelve la conexión con el servidor", _job.VideoId);
                _failing = false;
                Apply(command);

                bool more;
                lock (_lock) more = _log.Count > 0;
                if (!final || !more || command == AnalyzerCommand.Stop) return;
            }
        }
        catch (AnalyzerKeyRejectedException ex)
        {
            if (!_failing) _logger.LogError("Vídeo {Video}: {Reason}", _job.VideoId, ex.Message);
            _failing = true;
        }
        catch (AnalyzerServerException ex)
        {
            if (!_failing)
                _logger.LogWarning("Vídeo {Video}: no se pudo contar al servidor cómo va el análisis ({Reason}); se sigue analizando y se vuelve a intentar",
                    _job.VideoId, ex.Message);
            _failing = true;
        }
        finally
        {
            _sending.Release();
        }
    }

    private void Apply(AnalyzerCommand command)
    {
        if (command == AnalyzerCommand.Stop)
        {
            if (_stopped.IsCancellationRequested) return;
            _logger.LogInformation("Vídeo {Video}: el servidor dice que se pare (cancelado en la app, vídeo eliminado o ya no es de este trabajador)", _job.VideoId);
            _stopped.Cancel();
            return;
        }

        var paused = command == AnalyzerCommand.Pause;
        if (_control.Paused != paused)
            _logger.LogInformation("Vídeo {Video}: análisis {Action}", _job.VideoId, paused ? "en pausa (pedido en la app)" : "reanudado");
        _control.Set(paused);
    }

    private void Wake()
    {
        lock (_lock) _wake.TrySetResult();
    }

    // Un aviso llegado mientras no se esperaba no se pierde: la siguiente espera vuelve enseguida.
    private async Task WaitAsync(TimeSpan timeout, CancellationToken cancellationToken)
    {
        Task signal;
        lock (_lock) signal = _wake.Task;

        using (var delay = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
        {
            await Task.WhenAny(signal, Task.Delay(timeout, _clock, delay.Token));
            await delay.CancelAsync();
        }
        cancellationToken.ThrowIfCancellationRequested();

        lock (_lock)
        {
            if (_wake.Task.IsCompleted) _wake = NewSignal();
        }
    }

    private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);
}
