# Microsoft Teams para o WigiDash (OpenWigiDash)

Plugin do [OpenWigiDashManager](https://github.com/OpenWigiDash/OpenWigiDashManager) que controla o **novo Microsoft
Teams** (ms-teams.exe) pelo WigiDash: microfone, câmera, sair da reunião, reações, levantar a mão, chamada recebida e
notificações. Os tiles têm a cara do Teams: o roxo do Teams, o símbolo do Teams no canto e os emojis do próprio Teams.

## Widgets

| Widget | Tamanhos | O que faz |
|---|---|---|
| Teams: Microfone | Mini, Small, Wide | Toque liga e desliga o microfone. Vermelho quando está mudo. |
| Teams: Câmera | Mini, Small, Wide | Toque liga e desliga a câmera. Desligada = câmera cortada. |
| Teams: Sair da reunião | Mini, Small, Wide | **Segure** para sair (um toque só não sai). |
| Teams: Reação | Mini, Small, Wide | Manda a reação escolhida nas opções: Curtir, Amei, Aplausos, Risada ou Uau. |
| Teams: Levantar a mão | Mini, Small, Wide | Levanta e abaixa a mão. Âmbar com a mão levantada. |
| Teams: Chamada recebida | Wide, Small | Mostra quem liga e pisca. Toque à esquerda atende (só áudio, ou com vídeo nas opções), à direita recusa. |
| Teams: Notificações | Small, Wide, Large | Avisos de mensagem e menção: quem mandou, onde e o texto (dá para esconder o texto nas opções). O toque limpa. |

Sem reunião, os botões de reunião ficam apagados. Com o Teams fechado, todos mostram "Teams fechado".

## Como funciona

A Microsoft desligou a API local do Teams (a do Stream Deck) em 30/06/2026 e o Microsoft Graph não controla o
cliente de quem está na reunião. Então o plugin faz o que uma pessoa faria: lê a janela do Teams por
**UI Automation** (a acessibilidade do Windows) e aperta os botões dela.

- Os cliques vão direto para a janela do Teams, sem trazer o Teams para frente nem mexer no mouse. Funciona com o
  Teams atrás de outras janelas ou minimizado.
- O estado (microfone, câmera) vem do nome do botão no Teams, que muda na hora. Teams em português ou inglês.
- Chamada recebida e notificações vêm das janelinhas de aviso do próprio Teams (não das notificações do Windows),
  então funcionam com o Teams fechado na bandeja.
- A mão levantada só tem estado legível na janela compacta da reunião; na janela grande, o tile mostra o último toque.

Nada sai do PC: não há conta, chave nem servidor.

A ideia dos cliques postados e dos ids dos botões veio do
[streamdeck-teams-control](https://github.com/danswett/streamdeck-teams-control) (MIT). O código aqui é próprio.

## Instalar

Pela **Loja de plugins** do OpenWigiDashManager (pacote `OpenWigiDash.MSTeams` no nuget.org), ou pelo zip da
[release](https://github.com/OpenWigiDash/OpenWigiDash-MSTeams-Plugin/releases) na pasta
`%LOCALAPPDATA%\OpenWigiDash\Widgets\OpenWigiDash.MSTeams`.

## Desenvolver

```powershell
dotnet test tests/MSTeamsPlugin.Tests            # testes (Windows)
$env:OWD_PREVIEW_DIR = "$PWD\previews"; dotnet test tests/MSTeamsPlugin.Tests   # grava os tiles em PNG
.\deploy.ps1 -RestartManager                     # publica no Manager local
```

Para compilar contra o SDK clonado ao lado (`..\OpenWigiDashManager`): `-p:UseLocalOpenWigiSdk=true`.

## Créditos

- Símbolo do Teams nos tiles: desenho do [gilbarbara/logos](https://github.com/gilbarbara/logos) (CC0). Microsoft
  Teams é marca da Microsoft; este plugin não é da Microsoft.
- Emojis das reações: [Fluent Emoji](https://github.com/microsoft/fluentui-emoji) da Microsoft (MIT).
