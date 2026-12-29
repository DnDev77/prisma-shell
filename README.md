<p align="center">
  <img src="docs/prisma-logo.png" width="96" alt="Prisma Shell">
</p>

<h1 align="center">Prisma Shell</h1>

<p align="center">
  Um shell novo para o Windows 10, feito para quem programa e joga.<br>
  Dock, busca no centro da tela, ilha com IA e um visual escuro de vidro,<br>
  na cor de destaque que você escolher.
</p>

<p align="center">
  <a href="https://github.com/DnDev77/prisma-shell/releases/latest"><b>Baixar o instalador</b></a>
  ·
  <a href="https://dndev77.github.io/prisma-landing/">Site</a>
  ·
  <a href="#desinstalar">Desinstalar</a>
  ·
  <a href="#compilar">Compilar</a>
</p>

![Home](docs/screens/home.png)

## O que muda

**Dock.** Substitui a barra de tarefas e flutua sobre as janelas, com desfoque real do que está atrás. Apps fixados, janelas abertas, lembretes e widgets no mesmo lugar. Clique com o direito para personalizar e arraste os ícones para mudar a ordem.

Com mais de um monitor, cada um tem o seu Dock e o seu lugar: embaixo, à esquerda, à direita ou sem Dock. De lado, os widgets viram quadrados do tamanho dos ícones. Se não couber tudo na tela, os ícones encolhem e os últimos widgets da lista ficam de fora só naquele monitor.

**Busca no centro.** A tecla Windows abre a busca no meio da tela, não no canto. Acha apps, arquivos e configurações, faz contas, converte unidades e responde perguntas usando a IA de terminal que já está no seu PC: Claude Code, Codex, Gemini CLI, Copilot CLI, Qwen Code ou um modelo local do Ollama. Também dá para mandar a pergunta para o app de desktop do Claude ou do ChatGPT, já escrita. Sem nenhum deles, ela abre no navegador, no ChatGPT, no Claude ou no Perplexity.

Clique com o direito num resultado, ou aperte a seta para a direita, para ver as opções: executar como administrador (`Ctrl+Shift+Enter`), fixar no Dock, mostrar no Explorador, copiar o caminho, abrir no terminal e desinstalar.

![Busca](docs/screens/search-answer.png)

**Ilha.** Fica no topo da tela e mostra o que o Claude Code e o Codex estão fazendo, quanto você já usou de cada um e os pedidos de permissão, com Permitir e Negar ali mesmo. Gemini CLI, Copilot CLI, Qwen Code, OpenCode, Cursor Agent e Aider aparecem quando estão rodando, e os apps de desktop do Claude e do ChatGPT quando estão abertos. Também mostra o que está tocando, o que você copiou e as notificações.

![Ilha com IA](docs/screens/island-ai.png)
![Pedido de permissão](docs/screens/island-permission.png)

**Home.** Ao chegar na área de trabalho, uma Home em tela cheia com a data, seus números do dia, os widgets que você escolher e a busca. O botão Personalizar troca widgets e layout ali mesmo, sem abrir outra janela.

**Widgets.** Relógio, semana, clima, relógio mundial, contagem regressiva, lembretes, timer de foco, agentes de IA, contribuições do GitHub, Git do projeto, tocando agora, servidores locais (aparece quando há um rodando), desempenho, rede, disco, bateria e nota rápida. Ficam no Dock, na Home ou nos dois.

**Agenda e alarmes.** Clique no relógio para ver o mês, criar alarmes e conectar o Google Agenda pelo endereço secreto iCal: os eventos aparecem no calendário, com aviso 10 minutos antes.

**Capturar e gravar.** Na aba Bandeja da Ilha: foto da tela ou de uma área, e gravação em MP4 com o som do PC.

**Cor de destaque.** Violeta, azul, ciano, verde, âmbar, laranja, rosa, grafite ou qualquer outra, na roda de cores ou em hexadecimal. Uma cor só, aplicada no shell inteiro e nos papéis de parede do Prisma, que são refeitos na cor nova.

![Cor de destaque](docs/screens/customize-settings.png)

![Personalizar](docs/screens/customize.png)

**Prisma Hub.** Instala ferramentas de dev e de jogos pelo winget, direto das fontes oficiais. Node, Python, Git, VS Code, Docker, Steam, Discord e outras.

![Prisma Hub](docs/screens/hub.png)

E mais: wallpapers próprios (quatro animados, ou um vídeo seu), notificações no mesmo estilo da busca, troca de janelas com prévia e um modo jogo que tira tudo da frente.

## Instalar

1. Baixe o `Prisma Shell Setup.exe` em [Releases](https://github.com/DnDev77/prisma-shell/releases/latest).
2. Abra. Se o SmartScreen avisar, clique em **Mais informações** e **Executar assim mesmo** (o EXE ainda não é assinado).
3. Escolha os pacotes e clique em **Instalar**. O Windows pede permissão de administrador uma vez.

![Instalador](docs/screens/setup-picker.png)

| Pacote | O que faz |
| --- | --- |
| Prisma Shell | Dock, busca, ilha, home, widgets e Hub. Sempre instalado. |
| Visual | Tema escuro, acento violeta no Windows, wallpaper e tela de bloqueio. Esquema de cores no Windows Terminal e no VS Code (só se você ainda não tiver um `settings.json`). |
| Dev | Extensões e arquivos ocultos visíveis, caminhos longos, modo desenvolvedor e `RemoteSigned` no PowerShell. |
| Jogos | Modo de jogo, prioridade de GPU para jogos, sem gravação em segundo plano, mouse sem aceleração e plano de energia de desempenho máximo (só em desktop). |
| Privacidade e leveza | Sem telemetria, sem anúncios no Iniciar, sem Bing na busca e menos serviços e tarefas em segundo plano. |
| Remover apps | Remove apps pré-instalados como Candy Crush, Notícias e Clima. Desligado por padrão. |

**Requisitos:** Windows 10 versão 1809 ou mais novo, 64 bits, com .NET Framework 4.8 (já vem pelo Windows Update). No Windows 11 funciona, mas ainda é experimental.

## Desinstalar

Em **Configurações, Aplicativos, Prisma Shell, Desinstalar**. Antes de mudar qualquer coisa, o instalador anota o valor anterior de cada ajuste. O desinstalador devolve cada um, na ordem inversa, e apaga os arquivos.

Só não voltam os apps tirados pelo pacote **Remover apps**. Eles podem ser instalados de novo pela Microsoft Store.

Para ver o que seria alterado sem mudar nada:

```
"Prisma Shell Setup.exe" --dry-run --headless --groups visual,dev,games,privacy --out plano.txt
```

## Agentes de IA

Para a ilha saber o que os agentes estão fazendo, o Prisma Shell adiciona ganchos no `~/.claude/settings.json` (hooks) e no `~/.codex/config.toml` (notify), além de uma linha no seu perfil do PowerShell para avisar quando um comando longo termina. Tudo isso pode ser desligado em Personalizar, Ajustes, e sai no desinstalar.

Nada é enviado para servidores do Prisma. Não existe servidor do Prisma. As perguntas da busca vão para a CLI, o app ou o site de IA que você escolheu em Personalizar, Ajustes, Assistente, com a sua conta. As outras CLIs (Gemini, Copilot, Qwen, OpenCode, Cursor Agent, Aider) e os apps de desktop do Claude e do ChatGPT são só detectados pelo processo: nenhum arquivo deles é alterado. O widget Clima manda só o nome da cidade para o Open-Meteo. O endereço da sua agenda fica cifrado no PC, com a sua conta do Windows, e só é usado para baixar os eventos do próprio servidor da agenda.

![Ajustes de IA](docs/screens/customize-ai.png)

## Compilar

Não precisa de Visual Studio nem de SDK. O compilador C# do .NET Framework 4.8 já vem no Windows.

```
build.cmd          shell, agente, wallpapers e "Prisma Shell Setup.exe" em out\
build.cmd shell    só o shell e o agente
```

| Pasta | O que tem |
| --- | --- |
| `src` | O shell (WPF, só código, sem XAML) |
| `agent` | `prisma-agent.exe`, a ponte entre os ganchos do Claude Code e Codex e a ilha |
| `kit` | O instalador e desinstalador |
| `scripts` | Remoção de apps e instalação do winget quando ele não existe |
| `res` | Ícone, fontes Inter e o script do perfil do PowerShell |

Para testar sem trocar a barra do Windows:

```
out\PrismaShell.exe --preview        roda ao lado da barra do Windows
out\PrismaShell.exe --exit           fecha e devolve a barra
out\PrismaShell.exe --render-ui ui   desenha as telas em PNG, com dados de exemplo
```

## Licença

[MIT](LICENSE). A fonte Inter vem do projeto [rsms/inter](https://github.com/rsms/inter) sob a [SIL Open Font License 1.1](res/fonts/OFL.txt).
