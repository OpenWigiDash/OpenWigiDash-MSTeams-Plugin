namespace OpenWigiDash.MSTeams.Teams;

/// <summary>
/// Acesso ao Teams aberto no PC. O de verdade (<see cref="UiaTeamsDriver"/>) lê a árvore de UI Automation;
/// os testes usam um falso. Tudo roda numa thread só, a da <see cref="TeamsSession"/>.
/// </summary>
internal interface ITeamsDriver : IDisposable
{
    /// <summary>Uma leitura do Teams agora.</summary>
    TeamsSnapshot Poll();

    /// <summary>Aperta um botão da reunião (pelo AutomationId) sem trazer o Teams para frente.</summary>
    bool ClickMeeting(string automationId);

    /// <summary>Espera o botão aparecer na janela da reunião (ex.: item do menu de reações) e aperta.</summary>
    bool WaitAndClickMeeting(string automationId, TimeSpan timeout);

    /// <summary>O botão existe agora na janela da reunião (ex.: o menu de reações ainda está aberto).</summary>
    bool MeetingHas(string automationId);

    /// <summary>Aperta, na janelinha de aviso <paramref name="toast"/>, o primeiro botão cujo nome casa com algum padrão, na ordem.</summary>
    bool ClickToastButton(nint toast, IReadOnlyList<System.Text.RegularExpressions.Regex> names);
}

/// <summary>O que uma leitura viu.</summary>
/// <param name="Running">O Teams (ms-teams.exe) está aberto.</param>
/// <param name="Meeting">Botões da reunião em andamento; <c>null</c> = sem reunião.</param>
/// <param name="Toasts">Janelinhas de aviso abertas agora.</param>
internal sealed record TeamsSnapshot(bool Running, MeetingSnapshot? Meeting, IReadOnlyList<ToastSnapshot> Toasts)
{
    public static readonly TeamsSnapshot Closed = new(false, null, []);
}

/// <summary>
/// Nomes dos botões da reunião (o nome é a ação: ver <see cref="TeamsText"/>). <paramref name="HasReactions"/>: a
/// chamada tem o botão Reagir (a do Teams pessoal não tem).
/// </summary>
internal sealed record MeetingSnapshot(string? WindowTitle, string? MicName, string? CameraName, string? HandName, bool HasReactions = true);

/// <summary>Uma janelinha de aviso e o que tem dentro.</summary>
internal sealed record ToastSnapshot(nint Handle, IReadOnlyList<UiItem> Items);
