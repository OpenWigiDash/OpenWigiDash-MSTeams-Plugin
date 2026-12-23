using System.Drawing;
using System.Drawing.Imaging;
using System.Reflection;
using System.Runtime.InteropServices;
using OpenWigi.Sdk;
using OpenWigiDash.MSTeams.Rendering;
using OpenWigiDash.MSTeams.Teams;
using OpenWigiDash.MSTeams.Widgets;

namespace MSTeamsPlugin.Tests;

/// <summary>
/// Widgets desenhando cada estado em cada tamanho. Com a variável OWD_PREVIEW_DIR, grava os PNGs lá (prévia do
/// visual para revisar).
/// </summary>
[Collection("sessao")]
public sealed class WidgetTests : IDisposable
{
    private static readonly Assembly Plugin = typeof(TeamsWidgetBase).Assembly;
    private readonly FakeTeams _teams = new();
    private readonly TeamsSession _session;

    public WidgetTests()
    {
        _session = new TeamsSession(() => _teams) { ManualPolling = true };
        TeamsButtonInstance.SessionOverride = _session;
    }

    public void Dispose() => TeamsButtonInstance.SessionOverride = null;

    private static List<IWidget> LoadWidgets() => Plugin.GetCustomAttributes<OpenWigiWidgetAttribute>()
        .Select(a => (IWidget)Activator.CreateInstance(a.WidgetType)!)
        .ToList();

    [Fact]
    public void Sete_widgets_com_ficha_valida_e_ids_unicos()
    {
        var widgets = LoadWidgets();

        Assert.Equal(7, widgets.Count);
        Assert.All(widgets, w => Assert.Empty(w.Manifest.Validate()));
        Assert.Equal(widgets.Count, widgets.Select(w => w.Manifest.Id).Distinct().Count());
        Assert.All(widgets, w => Assert.StartsWith("Teams: ", w.Manifest.Name));
    }

    private static readonly (string Name, TeamsSnapshot Snapshot)[] States =
    [
        ("fechado", TeamsSnapshot.Closed),
        ("sem-reuniao", new TeamsSnapshot(true, null, [])),
        ("reuniao", FakeTeams.InMeeting(camera: "Desativar câmera", hand: "Abaixar a mão")),
        ("mudo", FakeTeams.InMeeting(mic: "Desativar mudo do microfone")),
        ("pessoal", FakeTeams.PersonalCall()),
        ("chamada", new TeamsSnapshot(true, null, [FakeTeams.CallToast(3, "Pedro Dias"), FakeTeams.MessageToast(4, "Ana Souza", "Pode revisar o PR hoje?")])),
    ];

    [Fact]
    public async Task Desenha_todos_os_estados_em_todos_os_tamanhos()
    {
        var dir = Environment.GetEnvironmentVariable("OWD_PREVIEW_DIR");
        foreach (var widget in LoadWidgets())
        {
            await widget.LoadAsync(new FakeContext(WidgetSize.Small).Host, default);
            foreach (var size in widget.Manifest.SupportedSizes)
            {
                var preview = await widget.GetPreviewAsync(size, new FakeContext(size).PixelSize, default);
                Assert.NotNull(preview);
                Save(dir, $"{Slug(widget)}-{size.Columns}x{size.Rows}-catalogo", preview!);
                foreach (var (name, snapshot) in States)
                {
                    _teams.Snapshot = snapshot;
                    _session.PollOnce(_teams);
                    var context = new FakeContext(size);
                    await using var instance = await widget.CreateInstanceAsync(context, default);
                    var frame = await instance.RenderAsync(RenderReason.Initial, default);
                    Assert.Equal(context.PixelSize, frame.Size);
                    Save(dir, $"{Slug(widget)}-{size.Columns}x{size.Rows}-{name}", frame);
                }
            }
        }
    }

    [Fact]
    public async Task Reacao_guarda_a_escolha()
    {
        var context = new FakeContext(WidgetSize.Small);
        await using (var first = (ReactionInstance)await new ReactionWidget().CreateInstanceAsync(context, default))
            await first.SaveOptionsAsync(new ReactionOptions { Reaction = TeamsReaction.Heart });

        await using var again = (ReactionInstance)await new ReactionWidget().CreateInstanceAsync(context, default);
        Assert.Equal(TeamsReaction.Heart, again.Options.Reaction);
    }

    [Theory]
    [InlineData(false, "Daily > Geral: Pode revisar?")]
    [InlineData(true, "Daily > Geral: nova mensagem")]
    public void Notificacao_pode_esconder_o_texto(bool hide, string body)
    {
        var n = new TeamsNotification("Ana", "Daily > Geral", "Pode revisar?", false, DateTimeOffset.Now);

        Assert.Equal(body, NotificationsInstance.Body(n, hide));
        Assert.Equal("@ Ana", NotificationsInstance.Title(n with { Mention = true }));
    }

    private static string Slug(IWidget widget) => widget.GetType().Name.Replace("Widget", "").ToLowerInvariant();

    private static void Save(string? dir, string name, WidgetFrame frame)
    {
        if (string.IsNullOrEmpty(dir))
            return;
        Directory.CreateDirectory(dir);
        using var bitmap = new Bitmap(frame.Size.Width, frame.Size.Height, PixelFormat.Format32bppArgb);
        var data = bitmap.LockBits(new Rectangle(0, 0, bitmap.Width, bitmap.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        Marshal.Copy(frame.Pixels.ToArray(), 0, data.Scan0, Math.Min(frame.Pixels.Length, data.Stride * bitmap.Height));
        bitmap.UnlockBits(data);
        bitmap.Save(Path.Combine(dir, name + ".png"), ImageFormat.Png);
    }
}
