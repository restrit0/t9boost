# Arquitetura

```
T9Boost.App  (interface WPF, sem privilégios)
   |                         \  linha de comando com operação enumerada + canal nomeado
   v                          v
T9Boost.Windows  <------  T9Boost.Elevado (administrador, sob demanda)
   |
   v
T9Boost.Core  (regras, sem dependência do Windows)
```

| Projeto | Responsabilidade |
| --- | --- |
| `src/T9Boost.Core` | Proteção, análise de arquivos, movimento seguro, catálogo de limpeza, diagnóstico, diário, configurações e verificação de atualizações |
| `src/T9Boost.Windows` | NTFS, pastas conhecidas, WMI, contadores, sensores, processos, Lixeira, integração com o Explorador e elevação |
| `src/T9Boost.Elevated` | Processo administrativo. Aceita somente as operações de `ElevatedOperation` |
| `src/T9Boost.Launcher` | `T9Boost.Leitor.exe`, nativo: aberto pela tarefa do Agendador, inicia somente a leitura da temperatura do processador |
| `src/T9Boost.App` | Janela, páginas, bandeja, temas e autoteste |
| `tools/T9Boost.Release` | Manifesto e verificação da publicação, usado só no pipeline |
| `tools/pipeline` | Classificação do risco de cada mudança e acompanhamento da publicação ([detalhes](docs/PUBLICACAO.md)) |
| `installer` | Script do Inno Setup |

## Módulos

- **Proteção** (`Files/ProtectionPolicy.cs`): avalia localização, conteúdo da pasta, nome, extensão e atributos. É consultada na análise e de novo antes de cada operação.
- **Arquivos antigos** (`Files/OldFileScanner.cs`): combina criação, modificação, último acesso (quando o Windows o registra) e a lista de recentes. A mais nova dessas datas define a inatividade.
- **Movimento seguro** (`Files/SafeFileMover.cs`): no mesmo volume, renomeia. Entre volumes, copia, grava em disco, relê, compara o SHA-256 e só então remove o original.
- **Operações** (`Recovery/FileOperationService.cs`): único ponto que move arquivos do usuário. Registra cada item no diário antes de tocá-lo.
- **Central de análise** (`Analysis`): dá a mesma forma ao que cada motor encontra, explica cada item e soma sem contar um arquivo duas vezes. `PcAnalyzer` só coordena os motores existentes; os resíduos de desenvolvimento e o tamanho dos programas saem do mapa de armazenamento, sem percorrer o disco outra vez.
- **Resíduos de desenvolvimento** (`Files/DevelopmentResidue.cs`): lista fechada de pastas recriáveis. É a única exceção à proteção de projetos e refaz a própria verificação no disco antes de remover. Detalhes em [docs/ANALISE.md](docs/ANALISE.md).
- **Programas** (`Programs`): classificação por evidência de uso. A desinstalação só abre o desinstalador oficial, relido do registro na hora.
- **Ajustes reversíveis** (`Recovery/ChangeStore.cs`): grava o valor original antes de mudar uma configuração.
- **Limpeza** (`Cleaning`): catálogo fechado de regras e lista de nomes que nunca são removidos.
- **Diagnóstico** (`Diagnostics/DiagnosticEngine.cs`): função pura sobre uma fotografia do computador, o que a torna testável sem hardware.
- **Desempenho** (`Performance`): estatísticas de quadros, limites térmicos, posição do painel e histórico de partidas, tudo testável sem hardware. `GameMonitor` captura e registra; `PerformanceHub` distribui as leituras do monitoramento existente ao painel e à página. Detalhes em [docs/PAINEL-FLUTUANTE.md](docs/PAINEL-FLUTUANTE.md).
- **CPU Boost** (`CpuBoost`): identificação por modelo, perfis, diagnóstico, carga de teste e comparação, tudo testável sem hardware. `PowerProfileManager` trabalha em uma cópia do plano de energia, registra antes, lê de volta e desfaz. `CpuBoostService` usa as leituras do `PerformanceHub`. Detalhes em [docs/CPU-BOOST.md](docs/CPU-BOOST.md).
- **Fan Boost** (`Fans`): `FanEngine` decide e confere a cada segundo, sem depender do Windows. Roda em um processo administrativo, com um vigia separado, e fala com a placa-mãe por `IFanHardware`. Detalhes em [docs/FAN-BOOST.md](docs/FAN-BOOST.md).
- **CS2 Boost** (`Cs2`): `Cs2SettingsManager` grava com cópia, registro e releitura; `FrameCollector` calcula as medidas; `Cs2Judge` decide; `Cs2BoostService` conduz os testes e reage à abertura e ao fechamento do jogo, sem consultas próprias. Reaproveita o PresentMon, os sensores e os planos de energia já existentes. Detalhes em [docs/CS2-BOOST.md](docs/CS2-BOOST.md).
- **GPU Boost** (`GpuBoost`): `FrameLimitController` decide o limite pelas médias do uso da placa; `GpuLimitManager` grava com registro e releitura; `NvidiaLimiter` fala com o driver pela NVAPI; `GpuBoostService` acompanha a partida com as leituras do `PerformanceHub`. Regras em [docs/GPU-BOOST.md](docs/GPU-BOOST.md).
- **Widgets** (`Widgets`): no Core, preferências, posição, ritmo e leitura da previsão. No Windows, `DesktopProbe` (papel de parede, cobertura e camadas) e `MediaSession`. No aplicativo, `WidgetController` abre as janelas e divide uma única leitura entre todos. Detalhes em [docs/WIDGETS.md](docs/WIDGETS.md).
- **Windows Glass** (`Glass`): no Core, o catálogo fechado de módulos com hashes, os estilos de cada nível e as regras de jogo e de travamento. No Windows, `GlassManager` baixa, liga, confirma e desfaz pelo Windhawk; `GlassService` liga isso a jogos, tema e T9Recovery, e `FolderGlass` mantém as janelas de pastas com o fundo da barra. `PanelGlass` faz o mesmo com o painel flutuante, a partir de `PanelFill`, no Core, e de `BackdropWindow`, a janela do desfoque. Detalhes em [docs/WINDOWS-GLASS.md](docs/WINDOWS-GLASS.md).
- **Ícones** (`Icons`): no Core, a lista fechada em `IconCatalog` e o `IconManager`, que troca, confere e desfaz. No Windows, `WindowsIconSystem` lê e grava o registro do usuário. Detalhes em [docs/ICONES.md](docs/ICONES.md).
- **Menu Iniciar** (`StartMenu`): no Core, o toque na tecla Windows (`WinKeyTap`), a pesquisa, os fixados e os jogos. No Windows, `StartTrigger` percebe o pedido, `StartApps` lê os aplicativos e `StartActions` abre. No aplicativo, `StartMenuController` escolhe quem responde, e os cinco desenhos ficam em `StartMenu/Looks.xaml`. Detalhes em [docs/MENU-INICIAR.md](docs/MENU-INICIAR.md).
- **Cursor** (`Cursors`): no Core, desenho, leitura estrita de `.cur` e `.ani` e `CursorManager`, que aplica, confere e desfaz. No Windows, `WindowsCursorSystem` lê e grava o registro. Detalhes em [docs/CURSOR.md](docs/CURSOR.md).
- **Atualizações** (`Updates`): verificação Sigstore e retorno à versão anterior.

## Dados locais

Ficam em `%LocalAppData%\T9Boost`: `t9boost.db` (configurações, diário e histórico), `logs` e `updates`. A quarentena fica onde o usuário escolher. A variável `T9BOOST_DATA` redireciona tudo, para testes.

## Desempenho

- As leituras param com a janela minimizada, na bandeja ou sem página interessada. Durante um jogo ou com o painel aberto, continuam no ritmo escolhido em Configurações; sem painel, na metade dele.
- O painel flutuante é desenhado pelo processador, só redesenha o que mudou e deixa de existir quando fechado.
- Fechar para a bandeja descarta a janela inteira; ela é recriada ao abrir.
- Análises usam prioridade de disco de fundo, pausam com um jogo aberto e podem ser canceladas.
- Tabelas e listas longas são virtualizadas. Gráficos são desenhados em uma única superfície.
