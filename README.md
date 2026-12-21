<p align="center">
  <img src="docs/prisma-logo.png" width="96" alt="Prisma Shell">
</p>

<h1 align="center">Prisma Shell</h1>

<p align="center">
  Um shell novo para o Windows 10, feito para quem programa e joga.<br>
  Dock, busca no centro da tela, ilha com IA e um visual escuro de vidro.
</p>

<p align="center">
  <a href="https://github.com/DnDev77/prisma-shell/releases/latest"><b>Baixar o instalador</b></a>
  ·
  <a href="#desinstalar">Desinstalar</a>
  ·
  <a href="#compilar">Compilar</a>
</p>

![Home](docs/screens/home.png)

## O que muda

**Dock.** Substitui a barra de tarefas. Apps fixados, janelas abertas, lembretes e widgets no mesmo lugar. Clique com o direito para personalizar.

**Busca no centro.** A tecla Windows abre a busca no meio da tela, não no canto. Acha apps, arquivos e configurações, faz contas, converte unidades e responde perguntas usando o Claude Code que já está no seu PC.

![Busca](docs/screens/search-answer.png)

**Ilha.** Fica no topo da tela e mostra o que o Claude Code e o Codex estão fazendo, quanto você já usou de cada um e os pedidos de permissão, com Permitir e Negar ali mesmo. Também mostra o que está tocando, o que você copiou e as notificações.

![Ilha com IA](docs/screens/island-ai.png)
![Pedido de permissão](docs/screens/island-permission.png)

**Home.** Ao entrar na área de trabalho, uma tela de boas vindas com a data, seus números do dia e a busca.

**Widgets.** Relógio, semana, lembretes, timer de foco, contribuições do GitHub, servidores locais rodando, desempenho e nota rápida.

![Personalizar](docs/screens/customize.png)

**Prisma Hub.** Instala ferramentas de dev e de jogos pelo winget, direto das fontes oficiais. Node, Python, Git, VS Code, Docker, Steam, Discord e outras.

![Prisma Hub](docs/screens/hub.png)

E mais: wallpapers próprios (inclusive vídeo), notificações no mesmo estilo da busca, troca de janelas com prévia e um modo jogo que tira tudo da frente.

## Instalar

1. Baixe o `Prisma Shell Setup.exe` em [Releases](https://github.com/DnDev77/prisma-shell/releases/latest).
2. Abra. Se o SmartScreen avisar, clique em **Mais informações** e **Executar assim mesmo** (o EXE ainda não é assinado).
3. Escolha os pacotes e clique em **Instalar**. O Windows pede permissão de administrador uma vez.

![Instalador](docs/screens/setup-picker.png)

| Pacote | O que faz |
| --- | --- |
| Prisma Shell | Dock, busca, ilha, home, widgets e Hub. Sempre instalado. |
| Visual | Tema escuro, acento violeta, wallpaper e tela de bloqueio. Esquema de cores no Windows Terminal e no VS Code (só se você ainda não tiver um `settings.json`). |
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

## Claude Code e Codex

Para a ilha saber o que os agentes estão fazendo, o Prisma Shell adiciona ganchos no `~/.claude/settings.json` (hooks) e no `~/.codex/config.toml` (notify), além de uma linha no seu perfil do PowerShell para avisar quando um comando longo termina. Tudo isso pode ser desligado em Personalizar, Ajustes, e sai no desinstalar.

Nada é enviado para servidores do Prisma. Não existe servidor do Prisma. As perguntas da busca vão para o Claude Code instalado no seu PC, com a sua conta.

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
