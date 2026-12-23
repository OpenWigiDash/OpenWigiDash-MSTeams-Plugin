using System.Text.RegularExpressions;
using OpenWigiDash.MSTeams.Teams;

namespace MSTeamsPlugin.Tests;

/// <summary>Teams simulado: o teste monta a leitura e vê os botões apertados.</summary>
internal sealed class FakeTeams : ITeamsDriver
{
    public TeamsSnapshot Snapshot { get; set; } = TeamsSnapshot.Closed;
    public List<string> Clicks { get; } = [];
    public HashSet<string> Present { get; } = [];
    public bool MenuStaysOpen { get; set; }

    public TeamsSnapshot Poll() => Snapshot;

    public bool ClickMeeting(string automationId)
    {
        if (Snapshot.Meeting is null)
            return false;
        Clicks.Add(automationId);
        if (automationId == TeamsIds.ReactionMenu)
        {
            // Abre (ou fecha) o menu com as reações e a mão.
            var open = !Present.Contains("like-button");
            foreach (var id in new[] { "like-button", "heart-button", "applause-button", "laugh-button", "surprised-button" })
            {
                if (open)
                    Present.Add(id);
                else
                    Present.Remove(id);
            }
        }
        else if (automationId.EndsWith("-button", StringComparison.Ordinal) && !MenuStaysOpen && automationId.Contains("like"))
            Present.Remove(automationId);
        return true;
    }

    public bool WaitAndClickMeeting(string automationId, TimeSpan timeout) => Present.Contains(automationId) && ClickMeeting(automationId);

    public bool MeetingHas(string automationId) => Present.Contains(automationId);

    public bool ClickToastButton(nint toast, IReadOnlyList<Regex> names)
    {
        var buttons = Snapshot.Toasts.Where(t => t.Handle == toast).SelectMany(t => t.Items).Where(i => i.Kind == UiKind.Button).ToList();
        foreach (var name in names)
        {
            if (buttons.FirstOrDefault(b => name.IsMatch(b.Name)) is { } button)
            {
                Clicks.Add(button.Name);
                return true;
            }
        }
        return false;
    }

    public void Dispose()
    {
    }

    public static TeamsSnapshot InMeeting(string mic = "Ativar mudo do microfone", string camera = "Ativar câmera", string? hand = null,
        params ToastSnapshot[] toasts) =>
        new(true, new MeetingSnapshot("Reunião em \"Daily\" | Empresa | Microsoft Teams", mic, camera, hand), toasts);

    /// <summary>Chamada com uma pessoa no Teams pessoal: título com o nome e sem o menu Reagir.</summary>
    public static TeamsSnapshot PersonalCall(string name = "Isabella de Lima Perez") =>
        new(true, new MeetingSnapshot($"{name} | Pessoal | alguem@outlook.com | Microsoft Teams", "Ativar mudo do microfone", "Desativar câmera", null, HasReactions: false), []);

    public static ToastSnapshot CallToast(nint handle, string caller) => new(handle,
    [
        new UiItem(UiKind.Text, "", caller),
        new UiItem(UiKind.Text, "", "está ligando para você"),
        new UiItem(UiKind.Text, "", "alguem@empresa.com - Empresa"),
        new UiItem(UiKind.Button, "", "Aceitar com vídeo"),
        new UiItem(UiKind.Button, "", "Aceitar com áudio"),
        new UiItem(UiKind.Button, "", "Recusar chamada"),
    ]);

    public static ToastSnapshot MessageToast(nint handle, string sender, string text) => new(handle,
    [
        new UiItem(UiKind.Text, "", sender),
        new UiItem(UiKind.Text, "", text),
        new UiItem(UiKind.Button, "", "Responder"),
    ]);
}
