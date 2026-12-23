using System.Text.RegularExpressions;

namespace OpenWigiDash.MSTeams.Teams;

/// <summary>
/// Leitura dos nomes que o Teams põe nos botões e nos avisos. Os botões de reunião não têm estado próprio
/// (sem TogglePattern): o nome é a ação, o contrário do estado ("Ativar mudo do microfone" = microfone ligado).
/// Português e inglês; o resto fica desconhecido (<c>null</c>).
/// </summary>
public static partial class TeamsText
{
    // \b: "desativar" contém "ativar".
    [GeneratedRegex(@"\bdesativar (o )?(microfone|som)|\bdesligar (o )?microfone|\bativar (o )?mudo|\bmute\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex MicOnPattern();

    [GeneratedRegex(@"\bativar (o )?(microfone|som)|\bligar (o )?microfone|\bdesativar (o )?mudo|\bdesfazer|\bunmute\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex MicOffPattern();

    [GeneratedRegex(@"\b(desativar|desligar) (a )?c[aâ]mera|\bturn camera off|\bcamera off", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CameraOnPattern();

    [GeneratedRegex(@"\b(ativar|ligar) (a )?c[aâ]mera|\bturn camera on|\bcamera on", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CameraOffPattern();

    [GeneratedRegex(@"^\s*(abaixar|lower)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex HandRaisedPattern();

    [GeneratedRegex(@"^\s*(levantar|raise)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex HandDownPattern();

    [GeneratedRegex(@"^\s*(aceitar|atender|accept|answer)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    internal static partial Regex AcceptPattern();

    [GeneratedRegex(@"^\s*(aceitar|atender|accept|answer)\b.*\b(v[ií]deo|video)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    internal static partial Regex AcceptVideoPattern();

    [GeneratedRegex(@"^\s*(aceitar|atender|accept|answer)\b.*\b([aá]udio|audio)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    internal static partial Regex AcceptAudioPattern();

    [GeneratedRegex(@"^\s*(recusar|rejeitar|decline|reject)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    internal static partial Regex DeclinePattern();

    [GeneratedRegex(@"\s*(est[aá] ligando( para voc[eê])?|is calling( you)?)\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CallingSuffix();

    [GeneratedRegex(@"\s*(@?mencionou voc[eê]|@?mentioned you)\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex MentionSuffix();

    /// <summary>Microfone ligado (<c>true</c>), mudo (<c>false</c>) ou nome desconhecido.</summary>
    public static bool? MicOn(string? buttonName) => Classify(buttonName, MicOnPattern(), MicOffPattern());

    public static bool? CameraOn(string? buttonName) => Classify(buttonName, CameraOnPattern(), CameraOffPattern());

    /// <summary>Mão levantada pelo nome do botão ("Abaixar" = levantada).</summary>
    public static bool? HandRaised(string? buttonName) => Classify(buttonName, HandRaisedPattern(), HandDownPattern());

    private static bool? Classify(string? name, Regex on, Regex off)
    {
        if (string.IsNullOrWhiteSpace(name))
            return null;
        if (on.IsMatch(name))
            return true;
        return off.IsMatch(name) ? false : null;
    }

    /// <summary>
    /// Nome da reunião pelo título da janela: 'Reunião em "Rocky" | Empresa | conta | Microsoft Teams' vira
    /// "Rocky". Sem aspas, o primeiro pedaço; a janela compacta não tem nome (<c>null</c>).
    /// </summary>
    public static string? MeetingTitle(string? windowTitle)
    {
        if (string.IsNullOrWhiteSpace(windowTitle))
            return null;
        var first = windowTitle.Split(" | ")[0].Trim();
        var open = first.IndexOfAny(['"', '“']);
        var close = first.LastIndexOfAny(['"', '”']);
        if (open >= 0 && close > open)
            return first[(open + 1)..close].Trim();
        if (first.Contains("compact", StringComparison.OrdinalIgnoreCase) || first.Equals("Microsoft Teams", StringComparison.OrdinalIgnoreCase))
            return null;
        return first.Length == 0 ? null : first;
    }

    /// <summary>
    /// Conta (organização) pelo título da janela: 'Reunião em "X" | Empresa | conta@... | Microsoft Teams' vira
    /// "Empresa" (o último pedaço antes do e-mail). Sem organização no título, <c>null</c>.
    /// </summary>
    public static string? AccountName(string? windowTitle)
    {
        if (string.IsNullOrWhiteSpace(windowTitle))
            return null;
        var parts = windowTitle.Split(" | ").Select(p => p.Trim()).ToList();
        if (parts.Count > 0 && parts[^1].Equals("Microsoft Teams", StringComparison.OrdinalIgnoreCase))
            parts.RemoveAt(parts.Count - 1);
        parts = parts.Where(p => !p.Contains('@')).ToList();
        return parts.Count >= 2 && parts[^1].Length > 0 ? parts[^1] : null;
    }

    /// <summary>Conta que recebe a chamada, pela linha "conta@... - Empresa" do aviso.</summary>
    public static string? CallAccount(IReadOnlyList<UiItem> items)
    {
        var line = items.FirstOrDefault(i => i.Kind == UiKind.Text && LooksLikeAccount(i.Name))?.Name;
        var dash = line?.LastIndexOf(" - ", StringComparison.Ordinal) ?? -1;
        return dash >= 0 ? line![(dash + 3)..].Trim() is { Length: > 0 } org ? org : null : null;
    }

    /// <summary>Título de reunião (com nome entre aspas) e não de chamada com uma pessoa.</summary>
    public static bool IsMeetingTitle(string? windowTitle)
    {
        var first = windowTitle?.Split(" | ")[0] ?? "";
        return first.IndexOfAny(['"', '“']) >= 0;
    }

    /// <summary>
    /// O que é uma janelinha de aviso do Teams: chamada recebida (botões de atender e recusar), notificação
    /// (textos de remetente, onde e mensagem) ou nada que interesse (dica do próprio Teams, ainda vazia).
    /// </summary>
    public static ToastContent Parse(IReadOnlyList<UiItem> items)
    {
        // Dicas do Teams ("Não precisa da janela flutuante?") têm ids ufd_*.
        if (items.Any(i => i.AutomationId.StartsWith("ufd_", StringComparison.OrdinalIgnoreCase)))
            return ToastContent.Ignore;

        var buttons = items.Where(i => i.Kind == UiKind.Button).Select(i => i.Name).ToList();
        var titleItem = items.FirstOrDefault(i => i.AutomationId.StartsWith("card-title", StringComparison.OrdinalIgnoreCase));
        var texts = items
            .Where(i => i.Kind == UiKind.Text && !i.AutomationId.StartsWith("card-title", StringComparison.OrdinalIgnoreCase))
            .Select(i => i.Name.Trim())
            .Where(t => t.Length > 0)
            .Distinct()
            .ToList();

        if (buttons.Any(b => AcceptPattern().IsMatch(b)) && buttons.Any(b => DeclinePattern().IsMatch(b)))
        {
            var caller = texts.FirstOrDefault(t => !CallingSuffix().IsMatch(t) && !LooksLikeAccount(t));
            if (caller is null && titleItem is not null)
                caller = CallingSuffix().Replace(titleItem.Name, "").Trim();
            return new ToastContent.Call(string.IsNullOrWhiteSpace(caller) ? "Chamada" : caller);
        }

        if (texts.Count == 0)
            return ToastContent.Pending;

        var senderLine = texts[0];
        var mention = texts.Any(t => MentionSuffix().IsMatch(t));
        var sender = MentionSuffix().Replace(senderLine, "").Trim();
        var where = texts.Skip(1).FirstOrDefault(t => t.Contains(" > ", StringComparison.Ordinal));
        var body = string.Join(" ", texts.Skip(1).Where(t => t != where && !MentionSuffix().IsMatch(t)));
        return new ToastContent.Message(sender.Length == 0 ? "Teams" : sender, where, body.Length == 0 ? null : body, mention);
    }

    /// <summary>Linha da conta que recebe a chamada ("nome@empresa.com - Empresa").</summary>
    private static bool LooksLikeAccount(string text) => text.Contains('@') && text.Contains('.');
}

public enum UiKind
{
    Text,
    Button,
    Other,
}

/// <summary>Um elemento lido da árvore de acessibilidade do Teams.</summary>
public sealed record UiItem(UiKind Kind, string AutomationId, string Name);

/// <summary>Conteúdo de uma janelinha de aviso do Teams.</summary>
public abstract record ToastContent
{
    public static readonly ToastContent Ignore = new IgnoreToast();
    public static readonly ToastContent Pending = new PendingToast();

    public sealed record Call(string Caller) : ToastContent;

    public sealed record Message(string Sender, string? Where, string? Body, bool Mention) : ToastContent;

    private sealed record IgnoreToast : ToastContent;

    /// <summary>Ainda sem texto (a árvore do Teams demora para montar): ler de novo.</summary>
    private sealed record PendingToast : ToastContent;
}
