using OpenWigi.Sdk;
using OpenWigiDash.MSTeams.Rendering;
using OpenWigiDash.MSTeams.Settings;
using OpenWigiDash.MSTeams.Teams;
using OpenWigiDash.MSTeams.Widgets;

[assembly: OpenWigiWidget(typeof(IncomingCallWidget))]
[assembly: OpenWigiWidget(typeof(NotificationsWidget))]

namespace OpenWigiDash.MSTeams.Widgets;

public sealed record IncomingCallOptions
{
    /// <summary>Atender já com a câmera ligada (padrão: só áudio).</summary>
    public bool AnswerWithVideo { get; init; }
}

/// <summary>
/// Chamada recebida: mostra quem liga, com Atender à esquerda e Recusar à direita. Pisca enquanto toca.
/// </summary>
public sealed class IncomingCallWidget : TeamsWidgetBase
{
    public override WidgetManifest Manifest { get; } = new()
    {
        Id = new Guid("1ffcfcaa-e756-452f-a71d-04388745a57e"),
        Name = "Teams: Chamada recebida",
        Version = typeof(TeamsWidgetBase).Assembly.GetName().Version ?? new Version(1, 0, 0),
        Author = "Victor Perez",
        Website = Website,
        Description = "Quando alguém liga no Teams, mostra quem é: toque à esquerda atende (só áudio, ou com vídeo nas opções) e à direita recusa. Durante a chamada, mostra com quem, há quanto tempo, de qual conta e o microfone e a câmera.",
        SupportedSizes = [WidgetSize.Wide, WidgetSize.Small],
    };

    protected override ButtonVisual Preview => new(Glyphs.Phone, "Chamada recebida");

    public override ValueTask<WidgetFrame?> GetPreviewAsync(WidgetSize size, PixelSize pixelSize, CancellationToken cancellationToken) =>
        ValueTask.FromResult<WidgetFrame?>(ButtonRenderer.RenderCall(pixelSize, PreviewTheme, "Pedro Dias", false, false));

    protected override TeamsButtonInstance CreateInstance(IWidgetContext context) => new IncomingCallInstance(context);
}

public sealed class IncomingCallInstance(IWidgetContext context) : TeamsOptionsInstance<IncomingCallOptions>(context)
{
    private static readonly TimeSpan PulseInterval = TimeSpan.FromMilliseconds(500);

    private CancellationTokenSource? _pulse;
    private bool _pulseOn;

    protected override string Glyph => Glyphs.Phone;
    protected override string Label => "Chamada recebida";

    public override Type? OptionsComponent => typeof(IncomingCallOptionsPanel);

    public override ValueTask<WidgetFrame> RenderAsync(RenderReason reason, CancellationToken cancellationToken)
    {
        if (Session.State is { Running: true, Call: { } call })
            return ValueTask.FromResult(ButtonRenderer.RenderCall(Context.PixelSize, Context.Theme, call.Caller, Options.AnswerWithVideo, _pulseOn,
                call.Account));
        if (Session.State is { Running: true, Meeting: { } meeting })
        {
            var elapsed = meeting.Since == default ? TimeSpan.Zero : Context.Host.Time.GetUtcNow() - meeting.Since;
            var name = meeting.Title ?? (meeting.IsMeeting ? "Reunião" : "Chamada");
            return ValueTask.FromResult(ButtonRenderer.RenderInCall(Context.PixelSize, Context.Theme, name, meeting.IsMeeting,
                elapsed < TimeSpan.Zero ? TimeSpan.Zero : elapsed, meeting.MicOn, meeting.CameraOn, meeting.Account));
        }
        return base.RenderAsync(reason, cancellationToken);
    }

    protected override ButtonVisual GetVisual() => new(Glyphs.Phone, "Nenhuma chamada");

    protected override async Task OnReadyTouchAsync(TouchEvent touch, CancellationToken cancellationToken)
    {
        if (touch.Kind != TouchKind.Tap || Session.State.Call is null)
            return;
        // Metade esquerda atende, direita recusa (como os botões desenhados).
        if (touch.X < Context.PixelSize.Width / 2)
            await RunAsync(() => Session.AnswerAsync(Options.AnswerWithVideo, cancellationToken)).ConfigureAwait(false);
        else
            await RunAsync(() => Session.DeclineAsync(cancellationToken)).ConfigureAwait(false);
    }

    /// <summary>Tocando, pisca; em chamada, redesenha a cada segundo para o tempo andar.</summary>
    protected override void OnStateChanged()
    {
        var active = Session.State.Call is not null || Session.State.Meeting is not null;
        if (active && _pulse is null)
        {
            _pulse = CancellationTokenSource.CreateLinkedTokenSource(Context.Stopping);
            _ = PulseAsync(_pulse.Token);
        }
        else if (!active && _pulse is not null)
        {
            _pulse.Cancel();
            _pulse = null;
            _pulseOn = false;
        }
    }

    private async Task PulseAsync(CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                await Task.Delay(PulseInterval, Context.Host.Time, token).ConfigureAwait(false);
                // Tocando: pisca a cada volta; em chamada, só o relógio anda.
                _pulseOn = Session.State.Call is not null && !_pulseOn;
                Context.RequestRender();
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    protected override void OnDisposing() => _pulse?.Cancel();
}

public sealed record NotificationsOptions
{
    /// <summary>Esconde o texto da mensagem (mostra só quem mandou e onde), para tela à vista de outros.</summary>
    public bool HideText { get; init; }
}

/// <summary>
/// Últimos avisos de mensagem e menção que o Teams mostrou: quem mandou, onde e o texto. O toque limpa.
/// </summary>
public sealed class NotificationsWidget : TeamsWidgetBase
{
    public override WidgetManifest Manifest { get; } = CreateManifest(
        new Guid("2decd2da-8517-41a7-b260-78f57f28f9da"),
        "Teams: Notificações",
        "Mostra os avisos de mensagem e menção do Teams (quem mandou, onde e o texto) e quantos chegaram. O toque limpa.",
        large: true);

    protected override ButtonVisual Preview => new(Glyphs.Message, "Notificações");

    protected override TeamsButtonInstance CreateInstance(IWidgetContext context) => new NotificationsInstance(context);
}

public sealed class NotificationsInstance(IWidgetContext context) : TeamsOptionsInstance<NotificationsOptions>(context)
{
    protected override string Glyph => Glyphs.Message;
    protected override string Label => "Notificações";

    public override Type? OptionsComponent => typeof(NotificationsOptionsPanel);

    /// <summary>Título da linha: quem mandou, com "@" quando é menção.</summary>
    internal static string Title(TeamsNotification n) => n.Mention ? $"@ {n.Sender}" : n.Sender;

    /// <summary>Texto da linha: onde e o que, ou só onde se o texto está escondido.</summary>
    internal static string? Body(TeamsNotification n, bool hideText)
    {
        var text = hideText ? (n.Mention ? "mencionou você" : "nova mensagem") : n.Body;
        return n.Where is { } where ? (string.IsNullOrEmpty(text) ? where : $"{where}: {text}") : text;
    }

    protected override ButtonVisual GetVisual()
    {
        var list = Session.Notifications;
        if (list.Count == 0)
            return new ButtonVisual(Glyph, "Nenhuma notificação");
        var unread = Session.UnreadCount;
        if (Context.PixelSize.Height >= 220)
            return new ButtonVisual(Glyph, list.Count == 1 ? "1 notificação" : $"{list.Count} notificações")
            {
                Badge = unread,
                Lines = list.Reverse().Take(6).Select(n => new ListLine(Title(n), Body(n, Options.HideText), n.Sender)).ToList(),
            };
        var last = list[^1];
        // A pessoa no lugar do ícone, com o balão de chat no canto para lembrar que é o Teams.
        return new ButtonVisual(Glyph, Title(last))
        {
            Avatar = last.Sender,
            GlyphBadge = Glyph,
            Badge = unread,
            Detail = Body(last, Options.HideText),
        };
    }

    protected override Task OnReadyTouchAsync(TouchEvent touch, CancellationToken cancellationToken)
    {
        if (touch.Kind == TouchKind.Tap)
            Session.ClearNotifications();
        return Task.CompletedTask;
    }
}
