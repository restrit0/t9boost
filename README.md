# T9Boost

**Otimize seu PC. Eleve seu desempenho.**

Software nativo para Windows 11 que diagnostica o computador, limpa arquivos descartáveis, encontra arquivos esquecidos e guarda tudo o que você remove em uma quarentena recuperável. Interface em português brasileiro.

## Baixar

[Versões publicadas](https://github.com/restrit0/t9boost/releases): baixe `T9Boost-Setup.exe` e execute.

- Windows 11 de 64 bits. Nenhum outro programa precisa ser instalado.
- O instalador ainda não tem certificado de assinatura de código, então o Windows SmartScreen pode avisar que o aplicativo não é reconhecido. Clique em **Mais informações** e em **Executar assim mesmo**. Para conferir a origem antes, veja [docs/ATUALIZACOES.md](docs/ATUALIZACOES.md).
- Depois da primeira instalação, o próprio T9Boost avisa e instala as novas versões.

## O que funciona na versão atual

| Área | Recursos |
| --- | --- |
| Início | Saúde de 0 a 100 com critérios visíveis, leituras em tempo real, componentes, jogos detectados e atividade |
| Análise do PC | Tudo o que ocupa espaço ou pesa, item por item, com limpeza, exclusão, transferência, desinstalação e inicialização na mesma página |
| Diagnóstico | Problemas com gravidade, evidência, impacto, confiança e recomendação; relatório exportável |
| Limpeza | 20 regras documentadas para Windows, navegadores e aplicativos, com simulação |
| Arquivos antigos | Busca por inatividade com evidências, filtros, seleção em massa, quarentena, transferência e exclusão definitiva |
| Armazenamento | Mapa visual, maiores arquivos, tipos, duplicatas por conteúdo e histórico |
| Painel flutuante e Desempenho | FPS, 1% low, uso e temperaturas sobre o jogo, histórico térmico e resultado de cada partida ([detalhes](docs/PAINEL-FLUTUANTE.md)) |
| CPU Boost | Perfis de energia reversíveis, otimização com prova, benchmark, estabilidade, diagnóstico térmico e assistente de BIOS ([detalhes](docs/CPU-BOOST.md)) |
| Fan Boost | Turbo Cooling, perfis e curvas para as ventoinhas da placa-mãe, com conferência, proteção térmica e devolução à BIOS ([detalhes](docs/FAN-BOOST.md)) |
| CS2 Boost | Benchmark, teste A/B com decisão automática, perfis gráficos e cuidado com o segundo plano para o Counter-Strike 2 ([detalhes](docs/CS2-BOOST.md)) |
| GPU Boost | Limite de FPS automático para o CS2 pelo driver da NVIDIA, com meta de uso da placa, calibração e diagnóstico de rede ([detalhes](docs/GPU-BOOST.md)) |
| Memória RAM | Pressão real de memória e consumo por aplicativo, com fechamento gentil |
| Hardware | Componentes, sensores disponíveis e SMART |
| Glass & Dock | Barra de tarefas em seis modos, flutuante e ajustável, com a bandeja separada, e transparência no Explorador, no Menu Iniciar e nas notificações, suspensa durante jogos e reversível ([detalhes](docs/WINDOWS-GLASS.md)) |
| Widgets | Relógio, calendário, previsão do tempo, anotações, medidores do computador e música na área de trabalho, cada um personalizável ([detalhes](docs/WIDGETS.md)) |
| Ícones | Os ícones do Windows trocados por outros, no estilo do macOS, com um clique, e devolvidos com outro, sem nada em segundo plano ([detalhes](docs/ICONES.md)) |
| Menu Iniciar | Cinco menus no lugar do original, trocados e devolvidos com um clique, sem alterar o Windows ([detalhes](docs/MENU-INICIAR.md)) |
| Cursor | Seis estilos gratuitos, importação de `.cur` e `.ani`, tamanho e um cursor para cada situação, sem nada em segundo plano ([detalhes](docs/CURSOR.md)) |
| Quarentena e T9Recovery | Restauração individual, em massa ou de uma operação inteira, e recuperação após queda de energia |
| Atualizações | Assinatura verificada, volta para a versão anterior |

O que ainda não existe, como a otimização do Windows com um clique, a otimização por jogo e o Diário do PC, está em [ROADMAP.md](ROADMAP.md).

## Princípios

- Nada pessoal é excluído sem a sua confirmação. Projetos, bancos de dados, credenciais, documentos fiscais, backups e pastas em nuvem são protegidos.
- Nenhum dado é enviado. As únicas conexões são a consulta de versões no GitHub, que pode ser desativada, o download do Windhawk, só se você ativar o Windows Glass, e a previsão do tempo da sua cidade, só com um menu ou o widget de previsão ligado e a localização permitida ou uma cidade escolhida.
- Leituras que não existem aparecem como não disponíveis. Não há números inventados.
- O aplicativo roda sem privilégios de administrador e pede autorização somente para a operação que precisa.

## Desenvolvimento

Requer o SDK do .NET 10.

```bash
dotnet build T9Boost.slnx
```

```bash
dotnet test tests/T9Boost.Core.Tests
```

Documentos: [arquitetura](ARCHITECTURE.md), [segurança](SECURITY.md), [testes](TESTING.md), [regras do projeto](CLAUDE.md), [mudanças](CHANGELOG.md) e a pasta [docs](docs).
