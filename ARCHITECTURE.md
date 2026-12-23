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
| `src/T9Boost.App` | Janela, páginas, bandeja, temas e autoteste |
| `tools/T9Boost.Release` | Manifesto e verificação da publicação, usado só no pipeline |
| `installer` | Script do Inno Setup |

## Módulos

- **Proteção** (`Files/ProtectionPolicy.cs`): avalia localização, conteúdo da pasta, nome, extensão e atributos. É consultada na análise e de novo antes de cada operação.
- **Arquivos antigos** (`Files/OldFileScanner.cs`): combina criação, modificação, último acesso (quando o Windows o registra) e a lista de recentes. A mais nova dessas datas define a inatividade.
- **Movimento seguro** (`Files/SafeFileMover.cs`): no mesmo volume, renomeia. Entre volumes, copia, grava em disco, relê, compara o SHA-256 e só então remove o original.
- **Operações** (`Recovery/FileOperationService.cs`): único ponto que move arquivos do usuário. Registra cada item no diário antes de tocá-lo.
- **Limpeza** (`Cleaning`): catálogo fechado de regras e lista de nomes que nunca são removidos.
- **Diagnóstico** (`Diagnostics/DiagnosticEngine.cs`): função pura sobre uma fotografia do computador, o que a torna testável sem hardware.
- **Desempenho** (`Performance`): estatísticas de quadros, limites térmicos, posição do painel e histórico de partidas, tudo testável sem hardware. `GameMonitor` captura e registra; `PerformanceHub` distribui as leituras do monitoramento existente ao painel e à página. Detalhes em [docs/PAINEL-FLUTUANTE.md](docs/PAINEL-FLUTUANTE.md).
- **Atualizações** (`Updates`): verificação Sigstore e retorno à versão anterior.

## Dados locais

Ficam em `%LocalAppData%\T9Boost`: `t9boost.db` (configurações, diário e histórico), `logs` e `updates`. A quarentena fica onde o usuário escolher. A variável `T9BOOST_DATA` redireciona tudo, para testes.

## Desempenho

- As leituras param com a janela minimizada, na bandeja ou sem página interessada. Durante um jogo ou com o painel aberto, continuam no ritmo escolhido em Configurações; sem painel, na metade dele.
- O painel flutuante é desenhado pelo processador, só redesenha o que mudou e deixa de existir quando fechado.
- Fechar para a bandeja descarta a janela inteira; ela é recriada ao abrir.
- Análises usam prioridade de disco de fundo, pausam com um jogo aberto e podem ser canceladas.
- Tabelas e listas longas são virtualizadas. Gráficos são desenhados em uma única superfície.
