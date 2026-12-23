using OpenWigiDash.MSTeams.Teams;

namespace MSTeamsPlugin.Tests;

/// <summary>Nomes reais lidos no Teams pt-BR (26334.1703, dez/2026) e os equivalentes em inglês.</summary>
public sealed class TeamsTextTests
{
    [Theory]
    [InlineData("Ativar mudo do microfone", true)]
    [InlineData("Desativar mudo do microfone", false)]
    [InlineData("Ativar mudo do microfone (Ctrl+Shift+M)", true)]
    [InlineData("Mute (Ctrl+Shift+M)", true)]
    [InlineData("Unmute (Ctrl+Shift+M)", false)]
    [InlineData("Microfone", null)]
    [InlineData("", null)]
    public void Microfone_pelo_nome_do_botao(string name, bool? on) => Assert.Equal(on, TeamsText.MicOn(name));

    [Theory]
    [InlineData("Desativar câmera", true)]
    [InlineData("Ativar câmera", false)]
    [InlineData("Desligar a câmera (Ctrl+Shift+O)", true)]
    [InlineData("Turn camera off (Ctrl+Shift+O)", true)]
    [InlineData("Turn camera on (Ctrl+Shift+O)", false)]
    public void Camera_pelo_nome_do_botao(string name, bool? on) => Assert.Equal(on, TeamsText.CameraOn(name));

    [Theory]
    [InlineData("Levantar", false)]
    [InlineData("Abaixar a mão", true)]
    [InlineData("Raise hand", false)]
    [InlineData("Lower hand", true)]
    public void Mao_pelo_nome_do_botao(string name, bool? raised) => Assert.Equal(raised, TeamsText.HandRaised(name));

    [Theory]
    [InlineData("Reunião em \"Rocky\" | Empresa | alguem@empresa.com | Microsoft Teams", "Rocky")]
    [InlineData("Modo de exibição compacto da reunião | Empresa | Microsoft Teams", null)]
    [InlineData("Daily | Empresa | Microsoft Teams", "Daily")]
    [InlineData("Microsoft Teams", null)]
    public void Nome_da_reuniao_pelo_titulo(string title, string? meeting) => Assert.Equal(meeting, TeamsText.MeetingTitle(title));

    [Theory]
    [InlineData("Reunião em \"Rocky\" | Empresa | Microsoft Teams", true)]
    [InlineData("Isabella de Lima Perez | Microsoft Teams", false)]
    public void Reuniao_ou_chamada_com_uma_pessoa(string title, bool meeting) => Assert.Equal(meeting, TeamsText.IsMeetingTitle(title));

    [Theory]
    [InlineData("Reunião em \"Rocky\" | Boneside | alguem@boneside.com.br | Microsoft Teams", "Boneside")]
    [InlineData("Chat | Engenharia | Rocky | Boneside | alguem@boneside.com.br | Microsoft Teams", "Boneside")]
    [InlineData("Isabella de Lima Perez | Microsoft Teams", null)]
    [InlineData("Isabella de Lima Perez | Pessoal | alguem@outlook.com | Microsoft Teams", "Pessoal")]
    public void Conta_pelo_titulo(string title, string? account) => Assert.Equal(account, TeamsText.AccountName(title));

    private static UiItem T(string name, string id = "") => new(UiKind.Text, id, name);
    private static UiItem B(string name) => new(UiKind.Button, "", name);

    [Fact]
    public void Chamada_recebida()
    {
        var content = TeamsText.Parse(
        [
            T("Pedro Dias está ligando para você", "card-title-fui-r1"),
            T("Pedro Dias"),
            T("está ligando para você"),
            T("alguem@empresa.com - Empresa"),
            B("Mais opções"), B("Ignorar notificação"), B("Aceitar com vídeo"), B("Aceitar com áudio"), B("Recusar chamada"),
        ]);

        Assert.Equal(new ToastContent.Call("Pedro Dias"), content);
    }

    [Fact]
    public void Chamada_so_com_o_titulo_usa_o_titulo()
    {
        var content = TeamsText.Parse([T("Ana está ligando para você", "card-title-x"), B("Aceitar com áudio"), B("Recusar chamada")]);

        Assert.Equal(new ToastContent.Call("Ana"), content);
    }

    [Fact]
    public void Mensagem()
    {
        var content = TeamsText.Parse(
        [
            T("Mensagem qualquer Pedro Dias", "card-title-fui-r2"),
            T("Pedro Dias"),
            T("Mensagem qualquer"),
            B("Mais opções"), B("Enviar reação"), B("Ignorar notificação"), B("Responder"),
        ]);

        Assert.Equal(new ToastContent.Message("Pedro Dias", null, "Mensagem qualquer", false), content);
    }

    [Fact]
    public void Mencao_com_canal()
    {
        var content = TeamsText.Parse(
        [
            T("Victor Perez teste Empresa > General Pedro Dias @mencionou você", "card-title-fui-r3"),
            T("Pedro Dias @mencionou você"),
            T("Empresa > General"),
            T("Victor Perez teste"),
            B("Responder"),
        ]);

        Assert.Equal(new ToastContent.Message("Pedro Dias", "Empresa > General", "Victor Perez teste", true), content);
    }

    [Fact]
    public void Dica_do_Teams_e_ignorada()
    {
        var content = TeamsText.Parse([T("Não precisa da janela flutuante?", "ufd_content_callMonitorHideOnMinimizeSuggestion"), B("OK")]);

        Assert.Equal(ToastContent.Ignore, content);
    }

    [Fact]
    public void Aviso_ainda_vazio_fica_pendente() => Assert.Equal(ToastContent.Pending, TeamsText.Parse([B("Ignorar notificação")]));

    [Theory]
    [InlineData("Aceitar com áudio", true, false)]
    [InlineData("Aceitar com vídeo", false, true)]
    [InlineData("Accept with audio", true, false)]
    [InlineData("Accept with video", false, true)]
    public void Botoes_de_atender(string name, bool audio, bool video)
    {
        Assert.Equal(audio, TeamsText.AcceptAudioPattern().IsMatch(name));
        Assert.Equal(video, TeamsText.AcceptVideoPattern().IsMatch(name));
        Assert.Matches(TeamsText.AcceptPattern(), name);
    }
}

public sealed class AvatarTests
{
    [Theory]
    [InlineData("Pedro Dias", "PD")]
    [InlineData("Victor Perez teste", "VT")]
    [InlineData("ana", "A")]
    [InlineData("Maria (Externo)", "ME")]
    [InlineData("  ", "?")]
    public void Iniciais(string name, string initials) =>
        Assert.Equal(initials, OpenWigiDash.MSTeams.Rendering.ButtonRenderer.Initials(name));

    [Fact]
    public void Cor_fixa_pelo_nome() =>
        Assert.Equal(OpenWigiDash.MSTeams.Rendering.ButtonRenderer.AvatarColor("Pedro Dias"),
            OpenWigiDash.MSTeams.Rendering.ButtonRenderer.AvatarColor(" pedro dias "));
}
