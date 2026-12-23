using OpenWigiDash.MSTeams.Teams;

namespace MSTeamsPlugin.Tests;

public sealed class SessionTests
{
    private readonly FakeTeams _teams = new();
    private readonly TeamsSession _session;

    public SessionTests() => _session = new TeamsSession(() => _teams);

    [Fact]
    public void Teams_fechado()
    {
        _session.PollOnce(_teams);

        Assert.Equal(TeamsState.Closed, _session.State);
    }

    [Fact]
    public void Reuniao_com_microfone_ligado_e_camera_desligada()
    {
        _teams.Snapshot = FakeTeams.InMeeting();

        _session.PollOnce(_teams);

        var meeting = _session.State.Meeting!;
        Assert.Equal(("Daily", true, false, false, true, true, "Empresa"),
            (meeting.Title, meeting.MicOn, meeting.CameraOn, meeting.HandRaised, meeting.IsMeeting, meeting.Reactions, meeting.Account));
    }

    [Fact]
    public void Chamada_pessoal_sem_reacoes_e_o_tempo_conta_do_comeco()
    {
        _teams.Snapshot = FakeTeams.PersonalCall();
        _session.PollOnce(_teams);
        var since = _session.State.Meeting!.Since;
        _teams.Snapshot = FakeTeams.PersonalCall() with { Meeting = FakeTeams.PersonalCall().Meeting! with { MicName = "Desativar mudo do microfone" } };
        _session.PollOnce(_teams);

        var meeting = _session.State.Meeting!;
        Assert.Equal("Isabella de Lima Perez", meeting.Title);
        Assert.False(meeting.IsMeeting);
        Assert.False(meeting.Reactions);
        Assert.False(meeting.MicOn);
        Assert.Equal(since, meeting.Since);
    }

    [Fact]
    public void Muda_e_avisa()
    {
        var changes = 0;
        _session.Changed += () => changes++;
        _teams.Snapshot = FakeTeams.InMeeting();
        _session.PollOnce(_teams);
        _session.PollOnce(_teams);
        _teams.Snapshot = FakeTeams.InMeeting(mic: "Desativar mudo do microfone");
        _session.PollOnce(_teams);

        Assert.Equal(2, changes);
        Assert.False(_session.State.Meeting!.MicOn);
    }

    [Fact]
    public void Chamada_tocando_e_depois_some()
    {
        _teams.Snapshot = new TeamsSnapshot(true, null, [FakeTeams.CallToast(7, "Pedro Dias")]);
        _session.PollOnce(_teams);
        var since = _session.State.Call!.Since;
        _session.PollOnce(_teams);

        Assert.Equal("Pedro Dias", _session.State.Call!.Caller);
        Assert.Equal("Empresa", _session.State.Call.Account);
        Assert.Equal(since, _session.State.Call.Since);
        Assert.Empty(_session.Notifications);

        _teams.Snapshot = new TeamsSnapshot(true, null, []);
        _session.PollOnce(_teams);
        Assert.Null(_session.State.Call);
    }

    [Fact]
    public void Aviso_conta_uma_vez_por_janela()
    {
        _teams.Snapshot = new TeamsSnapshot(true, null, [FakeTeams.MessageToast(5, "Ana", "Oi")]);
        _session.PollOnce(_teams);
        _session.PollOnce(_teams);

        var only = Assert.Single(_session.Notifications);
        Assert.Equal("Ana", only.Sender);
        Assert.Equal("Oi", only.Body);
        Assert.Equal(1, _session.UnreadCount);

        // A janela fecha e outra (o Windows pode até reaproveitar o handle) traz outro aviso.
        _teams.Snapshot = new TeamsSnapshot(true, null, []);
        _session.PollOnce(_teams);
        _teams.Snapshot = new TeamsSnapshot(true, null, [FakeTeams.MessageToast(5, "Bia", "Olá")]);
        _session.PollOnce(_teams);
        Assert.Equal(2, _session.Notifications.Count);
        Assert.Equal(2, _session.UnreadCount);

        _session.ClearNotifications();
        Assert.Empty(_session.Notifications);
        Assert.Equal(0, _session.UnreadCount);
    }

    [Fact]
    public void Guarda_no_maximo_os_ultimos_avisos()
    {
        for (var i = 1; i <= TeamsSession.MaxNotifications + 5; i++)
        {
            _teams.Snapshot = new TeamsSnapshot(true, null, [FakeTeams.MessageToast(i, $"P{i}", "x")]);
            _session.PollOnce(_teams);
        }

        Assert.Equal(TeamsSession.MaxNotifications, _session.Notifications.Count);
        Assert.Equal($"P{TeamsSession.MaxNotifications + 5}", _session.Notifications[^1].Sender);
    }

    [Fact]
    public async Task Atende_so_com_audio_por_padrao_e_com_video_se_pedir()
    {
        _teams.Snapshot = new TeamsSnapshot(true, null, [FakeTeams.CallToast(9, "Pedro")]);
        using (_session.Acquire())
        {
            await WaitAsync(() => _session.State.Call is not null);
            Assert.True(await _session.AnswerAsync(withVideo: false));
            Assert.True(await _session.AnswerAsync(withVideo: true));
            Assert.True(await _session.DeclineAsync());
        }

        Assert.Equal(["Aceitar com áudio", "Aceitar com vídeo", "Recusar chamada"], _teams.Clicks);
    }

    [Fact]
    public async Task Reacao_abre_o_menu_e_aperta()
    {
        _teams.Snapshot = FakeTeams.InMeeting();
        using (_session.Acquire())
        {
            await WaitAsync(() => _session.State.Meeting is not null);
            Assert.True(await _session.ReactAsync(TeamsReaction.Applause));
        }

        Assert.Equal([TeamsIds.ReactionMenu, "applause-button", TeamsIds.ReactionMenu], _teams.Clicks);
    }

    [Fact]
    public async Task Mao_na_janela_grande_vem_do_menu_e_o_estado_e_o_ultimo_toque()
    {
        _teams.Snapshot = FakeTeams.InMeeting();
        _teams.Present.Add("x");
        using (_session.Acquire())
        {
            await WaitAsync(() => _session.State.Meeting is not null);
            // A mão não está na barra: o menu ainda não tem o item, então falha e fecha o menu.
            Assert.False(await _session.ToggleHandAsync());
            _teams.Clicks.Clear();
            _teams.Present.Add(TeamsIds.RaiseHand);
            Assert.True(await _session.ToggleHandAsync());
            await WaitAsync(() => _session.State.Meeting?.HandRaised == true);
        }

        Assert.Equal([TeamsIds.RaiseHand], _teams.Clicks);
    }

    [Fact]
    public async Task Sem_reuniao_os_comandos_falham()
    {
        _teams.Snapshot = new TeamsSnapshot(true, null, []);
        using (_session.Acquire())
        {
            await WaitAsync(() => _session.State.Running);
            Assert.False(await _session.ToggleMicAsync());
            Assert.False(await _session.LeaveAsync());
            Assert.False(await _session.AnswerAsync(false));
        }
    }

    private static async Task WaitAsync(Func<bool> condition)
    {
        for (var i = 0; i < 100 && !condition(); i++)
            await Task.Delay(20);
        Assert.True(condition());
    }
}
