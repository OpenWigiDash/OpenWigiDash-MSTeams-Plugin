using Microsoft.Extensions.Logging;
using OpenWigi.Sdk;
using OpenWigiDash.MSTeams.Rendering;
using OpenWigiDash.MSTeams.Settings;
using OpenWigiDash.MSTeams.Teams;

namespace OpenWigiDash.MSTeams.Widgets;

/// <summary>
/// Base dos widgets do Teams. Cada função (microfone, câmera...) é um widget próprio no catálogo; todos usam a
/// mesma <see cref="TeamsSession"/>.
/// </summary>
public abstract class TeamsWidgetBase : IWidget
{
    protected const string Website = "https://github.com/OpenWigiDash/OpenWigiDash-MSTeams-Plugin";

    private IWidgetHost? _host;

    public abstract WidgetManifest Manifest { get; }

    /// <summary>O botão como aparece no catálogo.</summary>
    protected abstract ButtonVisual Preview { get; }

    protected abstract TeamsButtonInstance CreateInstance(IWidgetContext context);

    public ValueTask LoadAsync(IWidgetHost host, CancellationToken cancellationToken)
    {
        _host = host;
        TeamsSession.Shared.UseLogger(host.LoggerFactory);
        return ValueTask.CompletedTask;
    }

    public async ValueTask<IWidgetInstance> CreateInstanceAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        var instance = CreateInstance(context);
        await instance.LoadSettingsAsync(cancellationToken).ConfigureAwait(false);
        return instance;
    }

    public virtual ValueTask<WidgetFrame?> GetPreviewAsync(WidgetSize size, PixelSize pixelSize, CancellationToken cancellationToken) =>
        ValueTask.FromResult<WidgetFrame?>(ButtonRenderer.Render(pixelSize, _host?.Theme ?? new WidgetTheme(), Preview));

    protected WidgetTheme PreviewTheme => _host?.Theme ?? new WidgetTheme();

    /// <summary>
    /// Ficha padrão, como no Discord: Small e Wide; <paramref name="iconButton"/> acrescenta o Mini (botão de um
    /// toque só) e <paramref name="large"/> o Large (lista).
    /// </summary>
    protected static WidgetManifest CreateManifest(Guid id, string name, string description, bool iconButton = false,
        bool large = false) => new()
    {
        Id = id,
        Name = name,
        Version = typeof(TeamsWidgetBase).Assembly.GetName().Version ?? new Version(1, 0, 0),
        Author = "Victor Perez",
        Website = Website,
        Description = description,
        SupportedSizes = [.. iconButton ? [WidgetSize.Mini] : Array.Empty<WidgetSize>(), WidgetSize.Small, WidgetSize.Wide,
            .. large ? [WidgetSize.Large] : Array.Empty<WidgetSize>()],
    };
}

/// <summary>
/// Instância de um botão do Teams: desenha "Teams fechado" até o Teams abrir, e só aí repassa o desenho e os
/// toques para o widget concreto.
/// </summary>
public abstract class TeamsButtonInstance : IWidgetInstance
{
    private readonly IDisposable _lease;

    protected TeamsButtonInstance(IWidgetContext context)
    {
        Context = context;
        Session.Changed += OnSessionChanged;
        _lease = Session.Acquire();
    }

    protected IWidgetContext Context { get; }

    /// <summary>Os testes trocam pela sessão ligada ao Teams simulado.</summary>
    internal static TeamsSession? SessionOverride { get; set; }

    public TeamsSession Session { get; } = SessionOverride ?? TeamsSession.Shared;

    /// <summary>Algo que a tela de configurações mostra mudou (sessão ou configuração do widget).</summary>
    public event Action? Changed;

    protected abstract string Glyph { get; }

    protected abstract string Label { get; }

    /// <summary>Emoji no lugar do ícone, também no estado "Teams fechado".</summary>
    protected virtual string? Emoji => null;

    /// <summary>Componente Razor com as opções próprias do widget (parâmetro <c>Instance</c>), ou <c>null</c>.</summary>
    public virtual Type? OptionsComponent => null;

    public Type? SettingsComponent => typeof(TeamsSettings);

    protected internal virtual ValueTask LoadSettingsAsync(CancellationToken cancellationToken) => ValueTask.CompletedTask;

    /// <summary>Desenho com o Teams aberto.</summary>
    protected abstract ButtonVisual GetVisual();

    /// <summary>Toque com o Teams aberto.</summary>
    protected abstract Task OnReadyTouchAsync(TouchEvent touch, CancellationToken cancellationToken);

    public virtual ValueTask<WidgetFrame> RenderAsync(RenderReason reason, CancellationToken cancellationToken) =>
        ValueTask.FromResult(ButtonRenderer.Render(Context.PixelSize, Context.Theme, CurrentVisual()));

    public ButtonVisual CurrentVisual()
    {
        if (!Session.State.Running)
            return new ButtonVisual(Glyph, Label) { Detail = "Teams fechado", Dimmed = true, Emoji = Emoji };

        var visual = GetVisual();
        if (!_feedbackActive)
            return visual;
        // Retorno do toque por cima do desenho normal: verde com a barra esvaziando, ou vermelho se falhou.
        var elapsed = Context.Host.Time.GetUtcNow() - _feedbackStart;
        var remaining = 1 - Math.Clamp(elapsed / _feedbackLength, 0, 1);
        return visual with
        {
            Accent = _feedbackOk ? ButtonRenderer.Success : ButtonRenderer.Danger,
            Detail = _feedbackText ?? visual.Detail,
            Dimmed = false,
            Level = remaining,
        };
    }

    /// <summary>Desenho apagado de botão de reunião quando não há reunião.</summary>
    protected ButtonVisual NoMeeting() => new(Glyph, Label) { Detail = "Sem reunião", Dimmed = true, Emoji = Emoji };

    /// <summary>Apagado: a chamada não tem reações (Teams pessoal).</summary>
    protected ButtonVisual NoReactions() => new(Glyph, Label) { Detail = "Sem reações nesta chamada", Dimmed = true, Emoji = Emoji };

    private static readonly TimeSpan FeedbackFrame = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan FailureFeedback = TimeSpan.FromSeconds(2);
    protected static readonly TimeSpan DefaultFeedback = TimeSpan.FromMilliseconds(800);

    private DateTimeOffset _feedbackStart;
    private TimeSpan _feedbackLength;
    private bool _feedbackOk;
    private string? _feedbackText;
    private bool _feedbackActive;

    /// <summary>
    /// Mostra o retorno do toque: verde com uma barra que esvazia (sucesso) ou vermelho (falha). Chamar de novo
    /// durante a animação reinicia a contagem.
    /// </summary>
    protected void ShowFeedback(bool success, TimeSpan? length = null, string? text = null)
    {
        _feedbackOk = success;
        _feedbackText = text;
        _feedbackLength = length ?? (success ? DefaultFeedback : FailureFeedback);
        _feedbackStart = Context.Host.Time.GetUtcNow();
        if (_feedbackActive)
            return;
        _feedbackActive = true;
        _ = AnimateFeedbackAsync();
    }

    private async Task AnimateFeedbackAsync()
    {
        try
        {
            while (Context.Host.Time.GetUtcNow() - _feedbackStart < _feedbackLength)
            {
                Refresh();
                await Task.Delay(FeedbackFrame, Context.Host.Time, Context.Stopping).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            _feedbackActive = false;
            Refresh();
        }
    }

    /// <summary>Roda o comando; se o Teams não aceitou (botão não achado), mostra a falha.</summary>
    protected async Task RunAsync(Func<Task<bool>> command, bool confirm = false, string? failure = null)
    {
        var ok = await command().ConfigureAwait(false);
        if (!ok)
            ShowFeedback(false, text: failure ?? "Falhou");
        else if (confirm)
            ShowFeedback(true);
    }

    public async ValueTask OnTouchAsync(TouchEvent touch, CancellationToken cancellationToken)
    {
        if (!Session.State.Running)
            return;
        try
        {
            await OnReadyTouchAsync(touch, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is InvalidOperationException or TimeoutException)
        {
            Context.Logger.LogWarning(ex, "Teams: comando de {Widget} falhou", Label);
            ShowFeedback(false);
        }
    }

    /// <summary>Redesenha e avisa a tela de configurações.</summary>
    protected void Refresh()
    {
        Context.RequestRender();
        Changed?.Invoke();
    }

    private void OnSessionChanged()
    {
        OnStateChanged();
        Refresh();
    }

    /// <summary>A sessão mudou (antes do redesenho).</summary>
    protected virtual void OnStateChanged()
    {
    }

    protected virtual void OnDisposing()
    {
    }

    public ValueTask DisposeAsync()
    {
        OnDisposing();
        Session.Changed -= OnSessionChanged;
        _lease.Dispose();
        GC.SuppressFinalize(this);
        return ValueTask.CompletedTask;
    }
}

/// <summary>
/// Botão com opções próprias, guardadas como JSON na chave <c>options</c> das configurações da instância
/// (vão junto ao duplicar o widget).
/// </summary>
public abstract class TeamsOptionsInstance<TOptions>(IWidgetContext context) : TeamsButtonInstance(context)
    where TOptions : class, new()
{
    private const string OptionsKey = "options";

    public TOptions Options { get; private set; } = new();

    protected internal override async ValueTask LoadSettingsAsync(CancellationToken cancellationToken) =>
        Options = await Context.Settings.GetJsonAsync(OptionsKey, new TOptions(), cancellationToken: cancellationToken)
            .ConfigureAwait(false);

    public virtual async Task SaveOptionsAsync(TOptions options)
    {
        Options = options;
        await Context.Settings.SetJsonAsync(OptionsKey, options).ConfigureAwait(false);
        Refresh();
    }
}
