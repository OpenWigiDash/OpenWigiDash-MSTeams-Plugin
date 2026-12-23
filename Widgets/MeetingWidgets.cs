using OpenWigi.Sdk;
using OpenWigiDash.MSTeams.Rendering;
using OpenWigiDash.MSTeams.Settings;
using OpenWigiDash.MSTeams.Teams;
using OpenWigiDash.MSTeams.Widgets;

[assembly: OpenWigiWidget(typeof(MicrophoneWidget))]
[assembly: OpenWigiWidget(typeof(CameraWidget))]
[assembly: OpenWigiWidget(typeof(LeaveWidget))]
[assembly: OpenWigiWidget(typeof(ReactionWidget))]
[assembly: OpenWigiWidget(typeof(RaiseHandWidget))]

namespace OpenWigiDash.MSTeams.Widgets;

/// <summary>Liga e desliga o microfone na reunião. Vermelho quando está mudo.</summary>
public sealed class MicrophoneWidget : TeamsWidgetBase
{
    public override WidgetManifest Manifest { get; } = CreateManifest(
        new Guid("b2692141-5da2-43fe-b384-916354824d7c"),
        "Teams: Microfone",
        "Toque liga e desliga o microfone na reunião do Teams. Fica vermelho quando está mudo.",
        iconButton: true);

    protected override ButtonVisual Preview => new(Glyphs.Microphone, "Microfone");

    protected override TeamsButtonInstance CreateInstance(IWidgetContext context) => new MicrophoneInstance(context);
}

public sealed class MicrophoneInstance(IWidgetContext context) : TeamsButtonInstance(context)
{
    protected override string Glyph => Glyphs.Microphone;
    protected override string Label => "Microfone";

    protected override ButtonVisual GetVisual() => Session.State.Meeting switch
    {
        null => NoMeeting(),
        { MicOn: false } m => new ButtonVisual(Glyphs.MicrophoneOff, "Mudo") { Accent = ButtonRenderer.Danger, Detail = m.Title },
        { MicOn: true } m => new ButtonVisual(Glyphs.Microphone, "Microfone ligado") { Detail = m.Title },
        var m => new ButtonVisual(Glyphs.Microphone, "Microfone") { Detail = m.Title },
    };

    protected override Task OnReadyTouchAsync(TouchEvent touch, CancellationToken cancellationToken) =>
        touch.Kind == TouchKind.Tap && Session.State.Meeting is not null
            ? RunAsync(() => Session.ToggleMicAsync(cancellationToken))
            : Task.CompletedTask;
}

/// <summary>Liga e desliga a câmera na reunião. Desligada = a câmera cortada.</summary>
public sealed class CameraWidget : TeamsWidgetBase
{
    public override WidgetManifest Manifest { get; } = CreateManifest(
        new Guid("e032738c-d1bd-498b-a45e-2a9f5956262a"),
        "Teams: Câmera",
        "Toque liga e desliga a câmera na reunião do Teams.",
        iconButton: true);

    protected override ButtonVisual Preview => new(Glyphs.Video, "Câmera");

    protected override TeamsButtonInstance CreateInstance(IWidgetContext context) => new CameraInstance(context);
}

public sealed class CameraInstance(IWidgetContext context) : TeamsButtonInstance(context)
{
    protected override string Glyph => Glyphs.Video;
    protected override string Label => "Câmera";

    protected override ButtonVisual GetVisual() => Session.State.Meeting switch
    {
        null => NoMeeting(),
        { CameraOn: false } m => new ButtonVisual(Glyphs.Video, "Câmera desligada") { Slashed = true, Detail = m.Title },
        { CameraOn: true } m => new ButtonVisual(Glyphs.Video, "Câmera ligada") { Detail = m.Title },
        var m => new ButtonVisual(Glyphs.Video, "Câmera") { Detail = m.Title },
    };

    protected override Task OnReadyTouchAsync(TouchEvent touch, CancellationToken cancellationToken) =>
        touch.Kind == TouchKind.Tap && Session.State.Meeting is not null
            ? RunAsync(() => Session.ToggleCameraAsync(cancellationToken))
            : Task.CompletedTask;
}

/// <summary>Sai da reunião. Segurar (long press), para não sair por um toque sem querer.</summary>
public sealed class LeaveWidget : TeamsWidgetBase
{
    public override WidgetManifest Manifest { get; } = CreateManifest(
        new Guid("1489bda7-9e69-474d-945c-c7007aedc169"),
        "Teams: Sair da reunião",
        "Segure o botão para sair da reunião do Teams (um toque só não sai).",
        iconButton: true);

    protected override ButtonVisual Preview => new(Glyphs.HangUp, "Sair") { Accent = ButtonRenderer.Danger, GlyphBadge = Glyphs.Touch, BadgeHold = true };

    protected override TeamsButtonInstance CreateInstance(IWidgetContext context) => new LeaveInstance(context);
}

public sealed class LeaveInstance(IWidgetContext context) : TeamsButtonInstance(context)
{
    protected override string Glyph => Glyphs.HangUp;
    protected override string Label => "Sair";

    protected override ButtonVisual GetVisual() => Session.State.Meeting is { } m
        ? new ButtonVisual(Glyphs.HangUp, "Sair") { Accent = ButtonRenderer.Danger, Detail = "Segure para sair", GlyphBadge = Glyphs.Touch, BadgeHold = true }
        : NoMeeting();

    protected override Task OnReadyTouchAsync(TouchEvent touch, CancellationToken cancellationToken)
    {
        if (Session.State.Meeting is null)
            return Task.CompletedTask;
        if (touch.Kind == TouchKind.Tap)
        {
            // Lembra que precisa segurar, sem cara de erro: o próprio vermelho com a barra.
            ShowFeedback(false, TimeSpan.FromSeconds(1.2), "Segure para sair");
            return Task.CompletedTask;
        }
        return touch.Kind == TouchKind.LongPress ? RunAsync(() => Session.LeaveAsync(cancellationToken)) : Task.CompletedTask;
    }
}

public sealed record ReactionOptions
{
    public TeamsReaction Reaction { get; init; } = TeamsReaction.Like;
}

/// <summary>Manda uma reação (escolhida nas opções do widget) na reunião.</summary>
public sealed class ReactionWidget : TeamsWidgetBase
{
    public override WidgetManifest Manifest { get; } = CreateManifest(
        new Guid("0ca453f3-bf47-48b8-862e-fdb1df3ff2fc"),
        "Teams: Reação",
        "Toque manda uma reação na reunião do Teams: Curtir, Amei, Aplausos, Risada ou Uau (escolha nas opções).",
        iconButton: true);

    protected override ButtonVisual Preview => new(Glyphs.Emoji, "Curtir") { Emoji = "like" };

    protected override TeamsButtonInstance CreateInstance(IWidgetContext context) => new ReactionInstance(context);
}

public sealed class ReactionInstance(IWidgetContext context) : TeamsOptionsInstance<ReactionOptions>(context)
{
    protected override string Glyph => Glyphs.Emoji;
    protected override string Label => ReactionLabel(Options.Reaction);
    protected override string? Emoji => EmojiName(Options.Reaction);

    public override Type? OptionsComponent => typeof(ReactionOptionsPanel);

    public static string ReactionLabel(TeamsReaction reaction) => reaction switch
    {
        TeamsReaction.Heart => "Amei",
        TeamsReaction.Applause => "Aplausos",
        TeamsReaction.Laugh => "Risada",
        TeamsReaction.Surprised => "Uau",
        _ => "Curtir",
    };

    public static string EmojiName(TeamsReaction reaction) => reaction switch
    {
        TeamsReaction.Heart => "heart",
        TeamsReaction.Applause => "applause",
        TeamsReaction.Laugh => "laugh",
        TeamsReaction.Surprised => "surprised",
        _ => "like",
    };

    protected override ButtonVisual GetVisual() => Session.State.Meeting switch
    {
        null => NoMeeting(),
        { Reactions: false } => NoReactions(),
        _ => new ButtonVisual(Glyph, Label) { Emoji = Emoji },
    };

    protected override Task OnReadyTouchAsync(TouchEvent touch, CancellationToken cancellationToken) =>
        touch.Kind == TouchKind.Tap && Session.State.Meeting is { Reactions: true }
            ? RunAsync(() => Session.ReactAsync(Options.Reaction, cancellationToken), confirm: true)
            : Task.CompletedTask;
}

/// <summary>Levanta e abaixa a mão na reunião. Âmbar com a mão levantada.</summary>
public sealed class RaiseHandWidget : TeamsWidgetBase
{
    public override WidgetManifest Manifest { get; } = CreateManifest(
        new Guid("e5297968-082e-49f5-9598-871f72a91bfb"),
        "Teams: Levantar a mão",
        "Toque levanta e abaixa a mão na reunião do Teams.",
        iconButton: true);

    protected override ButtonVisual Preview => new(Glyphs.Emoji, "Levantar a mão") { Emoji = "hand" };

    protected override TeamsButtonInstance CreateInstance(IWidgetContext context) => new RaiseHandInstance(context);
}

public sealed class RaiseHandInstance(IWidgetContext context) : TeamsButtonInstance(context)
{
    protected override string Glyph => Glyphs.Emoji;
    protected override string Label => "Levantar a mão";
    protected override string? Emoji => "hand";

    protected override ButtonVisual GetVisual() => Session.State.Meeting switch
    {
        null => NoMeeting(),
        { Reactions: false } => NoReactions(),
        { HandRaised: true } => new ButtonVisual(Glyph, "Mão levantada") { Emoji = Emoji, Accent = ButtonRenderer.Raised },
        _ => new ButtonVisual(Glyph, Label) { Emoji = Emoji },
    };

    protected override Task OnReadyTouchAsync(TouchEvent touch, CancellationToken cancellationToken) =>
        touch.Kind == TouchKind.Tap && Session.State.Meeting is { Reactions: true }
            ? RunAsync(() => Session.ToggleHandAsync(cancellationToken))
            : Task.CompletedTask;
}
