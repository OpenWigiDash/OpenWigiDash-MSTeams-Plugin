using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace OpenWigiDash.MSTeams.Teams;

/// <summary>Reações do menu "Reagir" da reunião, com o AutomationId do item.</summary>
public enum TeamsReaction
{
    Like,
    Heart,
    Applause,
    Laugh,
    Surprised,
}

/// <summary>
/// Estado da reunião ou chamada em andamento. <c>null</c> nos campos = o Teams não disse.
/// <paramref name="IsMeeting"/>: reunião (nome entre aspas no título); senão, chamada com a pessoa do título.
/// <paramref name="Reactions"/>: tem o menu Reagir (a chamada do Teams pessoal não tem).
/// </summary>
public sealed record MeetingState(string? Title, bool? MicOn, bool? CameraOn, bool? HandRaised, bool IsMeeting = true,
    bool Reactions = true, DateTimeOffset Since = default, string? Account = null);

/// <summary>Chamada tocando agora; <paramref name="Account"/> é a conta (empresa) que recebe, se o aviso disser.</summary>
public sealed record IncomingCall(nint Toast, string Caller, DateTimeOffset Since, string? Account = null);

/// <summary>Um aviso de mensagem ou menção que o Teams mostrou.</summary>
public sealed record TeamsNotification(string Sender, string? Where, string? Body, bool Mention, DateTimeOffset At);

public sealed record TeamsState(bool Running, MeetingState? Meeting, IncomingCall? Call)
{
    public static readonly TeamsState Closed = new(false, null, null);
}

/// <summary>
/// A ligação com o Teams, uma só para todos os widgets: uma thread lê a janela do Teams algumas vezes por segundo
/// e executa os comandos, um de cada vez. Liga com o primeiro widget (<see cref="Acquire"/>) e para com o último.
/// </summary>
public sealed class TeamsSession
{
    public static TeamsSession Shared { get; } = new(() => new UiaTeamsDriver());

    /// <summary>Quantos avisos ficam guardados.</summary>
    public const int MaxNotifications = 20;

    private static readonly TimeSpan FastPoll = TimeSpan.FromMilliseconds(300);
    private static readonly TimeSpan SlowPoll = TimeSpan.FromSeconds(2);

    private readonly Func<ITeamsDriver> _driverFactory;
    private readonly object _gate = new();
    private readonly BlockingCollection<Action<ITeamsDriver>> _commands = new();
    private readonly List<TeamsNotification> _notifications = [];
    private readonly HashSet<nint> _seenToasts = [];
    private int _leases;
    private volatile bool _handGuess;
    private Thread? _thread;
    private CancellationTokenSource? _stop;
    private ILogger _logger = NullLogger.Instance;
    private TimeProvider _time = TimeProvider.System;

    internal TeamsSession(Func<ITeamsDriver> driverFactory) => _driverFactory = driverFactory;

    /// <summary>Estado ou avisos mudaram. Vem da thread do Teams.</summary>
    public event Action? Changed;

    public TeamsState State { get; private set; } = TeamsState.Closed;

    /// <summary>Avisos recebidos, do mais antigo para o mais novo.</summary>
    public IReadOnlyList<TeamsNotification> Notifications
    {
        get
        {
            lock (_gate)
                return _notifications.ToArray();
        }
    }

    /// <summary>Avisos desde a última limpeza.</summary>
    public int UnreadCount { get; private set; }

    public void UseLogger(ILoggerFactory factory) => _logger = factory.CreateLogger("OpenWigiDash.MSTeams");

    internal void UseTime(TimeProvider time) => _time = time;

    /// <summary>Testes de desenho: sem thread, o teste chama <see cref="PollOnce"/>.</summary>
    internal bool ManualPolling { get; init; }

    /// <summary>Liga a leitura enquanto houver alguém segurando; devolve o que solta.</summary>
    public IDisposable Acquire()
    {
        lock (_gate)
        {
            if (_leases++ == 0 && !ManualPolling)
                Start();
        }
        return new Lease(this);
    }

    private void Release()
    {
        lock (_gate)
        {
            if (--_leases == 0 && !ManualPolling)
                Stop();
        }
    }

    private void Start()
    {
        _stop = new CancellationTokenSource();
        var token = _stop.Token;
        _thread = new Thread(() => Run(token)) { IsBackground = true, Name = "OpenWigiDash Teams" };
        _thread.Start();
    }

    private void Stop()
    {
        _stop?.Cancel();
        _stop = null;
        _thread = null;
    }

    private void Run(CancellationToken token)
    {
        ITeamsDriver? driver = null;
        try
        {
            driver = _driverFactory();
            while (!token.IsCancellationRequested)
            {
                PollOnce(driver);
                var wait = State.Running ? FastPoll : SlowPoll;
                // Comando chegando corta a espera; depois dele lê de novo, para o tile mudar logo.
                if (_commands.TryTake(out var command, (int)wait.TotalMilliseconds, token))
                    RunCommand(driver, command);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Teams: a leitura parou");
        }
        finally
        {
            driver?.Dispose();
            // Se outro widget já religou a leitura, quem manda no estado é a thread nova.
            lock (_gate)
            {
                if (_stop is null)
                    SetState(TeamsState.Closed);
            }
        }
    }

    private void RunCommand(ITeamsDriver driver, Action<ITeamsDriver> command)
    {
        try
        {
            command(driver);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Teams: comando falhou");
        }
    }

    /// <summary>Uma leitura: atualiza o estado e guarda os avisos novos. Público para os testes.</summary>
    internal void PollOnce(ITeamsDriver driver)
    {
        TeamsSnapshot snapshot;
        try
        {
            snapshot = driver.Poll();
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Teams: leitura falhou");
            return;
        }

        var now = _time.GetUtcNow();
        IncomingCall? call = null;
        var notificationsChanged = false;
        var open = new HashSet<nint>();
        foreach (var toast in snapshot.Toasts)
        {
            open.Add(toast.Handle);
            switch (TeamsText.Parse(toast.Items))
            {
                case ToastContent.Call c:
                    // Chamada continua tocando enquanto a janelinha existir.
                    call = State.Call is { } current && current.Toast == toast.Handle
                        ? current
                        : new IncomingCall(toast.Handle, c.Caller, now, TeamsText.CallAccount(toast.Items));
                    break;
                case ToastContent.Message m when _seenToasts.Add(toast.Handle):
                    lock (_gate)
                    {
                        _notifications.Add(new TeamsNotification(m.Sender, m.Where, m.Body, m.Mention, now));
                        if (_notifications.Count > MaxNotifications)
                            _notifications.RemoveAt(0);
                        UnreadCount = Math.Min(UnreadCount + 1, 99);
                    }
                    notificationsChanged = true;
                    _logger.LogDebug("Teams: aviso novo");
                    break;
                case var c when c == ToastContent.Ignore:
                    _seenToasts.Add(toast.Handle);
                    break;
            }
        }
        // O Windows reaproveita handles: esquece os que fecharam.
        _seenToasts.IntersectWith(open);

        MeetingState? meeting = null;
        if (snapshot.Meeting is { } m2)
        {
            // A mão só tem nome legível na janela compacta; na grande vale o último toque.
            var hand = TeamsText.HandRaised(m2.HandName);
            if (hand is { } known)
                _handGuess = known;
            // Começo da chamada: o da leitura anterior, para o tempo não zerar a cada volta.
            var since = State.Meeting?.Since is { } previous && previous != default ? previous : now;
            meeting = new MeetingState(TeamsText.MeetingTitle(m2.WindowTitle), TeamsText.MicOn(m2.MicName),
                TeamsText.CameraOn(m2.CameraName), hand ?? _handGuess, TeamsText.IsMeetingTitle(m2.WindowTitle),
                m2.HasReactions, since, TeamsText.AccountName(m2.WindowTitle));
        }
        else
            _handGuess = false;

        var changed = SetState(new TeamsState(snapshot.Running, meeting, call), notify: false);
        if (changed || notificationsChanged)
            Changed?.Invoke();
    }

    private bool SetState(TeamsState state, bool notify = true)
    {
        if (state == State)
            return false;
        State = state;
        if (notify)
            Changed?.Invoke();
        return true;
    }

    /// <summary>Esquece os avisos (o toque no widget de notificações).</summary>
    public void ClearNotifications()
    {
        lock (_gate)
        {
            _notifications.Clear();
            UnreadCount = 0;
        }
        Changed?.Invoke();
    }

    /// <summary>Zera só o contador, mantendo a lista.</summary>
    public void MarkNotificationsRead()
    {
        UnreadCount = 0;
        Changed?.Invoke();
    }

    /// <summary>Roda <paramref name="command"/> na thread do Teams e devolve se deu certo.</summary>
    private Task<bool> EnqueueAsync(Func<ITeamsDriver, bool> command, CancellationToken cancellationToken)
    {
        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (_thread is null)
        {
            done.SetResult(false);
            return done.Task;
        }
        _commands.Add(driver =>
        {
            try
            {
                done.TrySetResult(command(driver));
            }
            catch (Exception ex)
            {
                done.TrySetException(ex);
            }
        }, cancellationToken);
        return done.Task;
    }

    public Task<bool> ToggleMicAsync(CancellationToken cancellationToken = default) =>
        EnqueueAsync(d => d.ClickMeeting(TeamsIds.Microphone), cancellationToken);

    public Task<bool> ToggleCameraAsync(CancellationToken cancellationToken = default) =>
        EnqueueAsync(d => d.ClickMeeting(TeamsIds.Camera), cancellationToken);

    public Task<bool> LeaveAsync(CancellationToken cancellationToken = default) =>
        EnqueueAsync(d => d.ClickMeeting(TeamsIds.HangUp), cancellationToken);

    /// <summary>Abre o menu Reagir, aperta a reação e fecha o menu se ele ficou aberto.</summary>
    public Task<bool> ReactAsync(TeamsReaction reaction, CancellationToken cancellationToken = default) =>
        EnqueueAsync(d => FromMenu(d, TeamsIds.Reaction(reaction)), cancellationToken);

    /// <summary>
    /// Levanta ou abaixa a mão: o botão fica na barra da janela compacta e dentro do menu Reagir na janela
    /// grande da reunião.
    /// </summary>
    public Task<bool> ToggleHandAsync(CancellationToken cancellationToken = default) =>
        EnqueueAsync(d =>
        {
            var ok = d.MeetingHas(TeamsIds.RaiseHand) ? d.ClickMeeting(TeamsIds.RaiseHand) : FromMenu(d, TeamsIds.RaiseHand);
            if (ok)
                _handGuess = !(State.Meeting?.HandRaised ?? false);
            return ok;
        }, cancellationToken);

    private static bool FromMenu(ITeamsDriver driver, string item)
    {
        if (!driver.ClickMeeting(TeamsIds.ReactionMenu))
            return false;
        if (!driver.WaitAndClickMeeting(item, TimeSpan.FromSeconds(2.5)))
        {
            driver.ClickMeeting(TeamsIds.ReactionMenu);
            return false;
        }
        // Com a reunião na frente o menu às vezes não fecha sozinho.
        Thread.Sleep(700);
        if (driver.MeetingHas(item))
            driver.ClickMeeting(TeamsIds.ReactionMenu);
        return true;
    }

    /// <summary>Atende a chamada tocando: só com áudio, ou com vídeo.</summary>
    public Task<bool> AnswerAsync(bool withVideo, CancellationToken cancellationToken = default)
    {
        if (State.Call is not { } call)
            return Task.FromResult(false);
        IReadOnlyList<System.Text.RegularExpressions.Regex> order = withVideo
            ? [TeamsText.AcceptVideoPattern(), TeamsText.AcceptPattern()]
            : [TeamsText.AcceptAudioPattern(), TeamsText.AcceptPattern()];
        return EnqueueAsync(d => d.ClickToastButton(call.Toast, order), cancellationToken);
    }

    public Task<bool> DeclineAsync(CancellationToken cancellationToken = default)
    {
        if (State.Call is not { } call)
            return Task.FromResult(false);
        return EnqueueAsync(d => d.ClickToastButton(call.Toast, [TeamsText.DeclinePattern()]), cancellationToken);
    }

    private sealed class Lease(TeamsSession session) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
                session.Release();
        }
    }
}

/// <summary>AutomationIds dos botões da reunião (iguais em todos os idiomas).</summary>
public static class TeamsIds
{
    public const string Microphone = "microphone-button";
    public const string Camera = "video-button";
    public const string HangUp = "hangup-button";
    public const string ReactionMenu = "reaction-menu-button";
    public const string RaiseHand = "raisehands-button";

    public static string Reaction(TeamsReaction reaction) => reaction switch
    {
        TeamsReaction.Heart => "heart-button",
        TeamsReaction.Applause => "applause-button",
        TeamsReaction.Laugh => "laugh-button",
        TeamsReaction.Surprised => "surprised-button",
        _ => "like-button",
    };
}
