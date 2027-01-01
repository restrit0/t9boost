# Roteiro e situação do projeto

Atualize este arquivo ao concluir cada etapa. Ele permite continuar o desenvolvimento em outra sessão.

## Situação

| Versão | Situação |
| --- | --- |
| 0.1 | `0.1.0-beta.45` [publicada](https://github.com/restrit0/t9boost/releases/tag/v0.1.0-beta.45) em 01/01/2027; aguarda validação no computador do usuário |
| 1.0 | Em andamento, por etapas |
| 2.0 | Planejada |
| 3.0 | Planejada |

## 0.1: concluído

- [x] Estrutura, identidade visual, painel, inventário de hardware e diagnóstico
- [x] Análise de armazenamento, duplicatas e arquivos antigos
- [x] Limpeza segura e modo de simulação
- [x] Quarentena, transferência entre discos e T9Recovery
- [x] Instalador, GitHub Actions, GitHub Releases e atualização com assinatura verificada
- [ ] Validação no computador do usuário (lista em [TESTING.md](TESTING.md))

## 0.1: ajustes pedidos depois do uso

- [x] Painel flutuante abre junto com o Windows (beta.9)
- [x] Temperatura do processador com instalação guiada do leitor (beta.10)
- [x] Temperatura do processador sem o aviso do Windows a cada abertura (beta.12; a beta.11 foi reprovada na publicação e não saiu)
- [x] Autorização da temperatura pedida uma única vez, e painel flutuante com o mesmo vidro da barra (beta.23; a beta.22 foi reprovada nos testes e não saiu)
- [x] CPU Boost: perfis, otimização inteligente, benchmark, estabilidade e assistente de BIOS (beta.12, [detalhes](docs/CPU-BOOST.md))
- [x] Fan Boost: Turbo Cooling, perfis, curvas, teste e proteção das ventoinhas (beta.13, [detalhes](docs/FAN-BOOST.md)). Falta confirmar em uma placa-mãe real
- [x] Glass & Dock com barra flutuante e widgets da área de trabalho (beta.15; a beta.14 foi reprovada na publicação e não saiu; detalhes em [Glass](docs/WINDOWS-GLASS.md) e [widgets](docs/WIDGETS.md))
- [x] Seis modos para a barra de tarefas e cursor do mouse (beta.15, [detalhes](docs/CURSOR.md))
- [x] Cinco menus Iniciar com troca em um clique (beta.29, [detalhes](docs/MENU-INICIAR.md))
- [x] Menus saindo do botão Iniciar, previsão igual à da barra do Windows e coluna de jogos no Painel (beta.30)
- [x] Fast, Smart e Safe Build: testes conforme o risco, em paralelo, e publicação automática (beta.31, [detalhes](docs/PUBLICACAO.md))
- [x] Painel organizado pelo usuário, com céu, próximas horas, GPU e temperaturas; barra sem quadros e com bordas limpas (beta.32)
- [x] Zoom e menus na taxa do monitor, ícones da barra nítidos também parados e cidade reconhecida pelo Windows (beta.33)
- [x] Ícones da barra buscados de novo quando faltam, troca de ícone nos menus e Painel mais compacto (beta.34)
- [x] Painel sem quadros atrás dos programas, jogos em preto com pontos e vídeo no formato original (beta.35)
- [x] Painel conforme a imagem de referência do dono, com brilho nos jogos e setas no calendário (beta.36)
- [x] Brilho dos jogos mais suave e fixados em cinco colunas (beta.37)
- [x] Brilho dos jogos calibrado pelo print do dono (beta.38)
- [x] Brilho contínuo e ícone próprio em PNG, ICO, SVG, WebP e JPG (beta.39)
- [x] Arraste magnético e elástico, com nove posições prontas, nos widgets e no painel (beta.40)
- [x] Painel flutuante em uma faixa e FPS do desktop pelo compositor do Windows (beta.42)
- [x] Motor nativo em Rust: medido; por decisão do dono, só para novidades ([docs/MOTOR-NATIVO.md](docs/MOTOR-NATIVO.md))
- [x] Janelas de pastas com a mesma opacidade, desfoque e estilo da barra; macOS Experience retirado a pedido do dono (beta.18; a beta.16 e a beta.17 foram reprovadas na publicação e não saíram; [detalhes](docs/WINDOWS-GLASS.md#janelas-de-pastas))

## 1.0: central de análise e otimização

Pedido de 24/12/2026, entregue por etapas. Cada etapa sai em uma versão testada.

- [x] **beta.7** Central de análise: resultados item por item, seleção em massa, uma confirmação, exclusão, transferência, desinstalação, resíduos de desenvolvimento, inicialização reversível e resumo com espaço medido
- [x] **beta.8** Personalização com o Windows Glass: transparência na interface do Windows pelo Windhawk, reversível e suspensa durante jogos ([detalhes](docs/WINDOWS-GLASS.md))
- [ ] Limpeza completa: Windows.old e drivers antigos por mecanismos oficiais, mais regras por aplicativo, relatório por aplicativo
- [ ] Armazenamento: filtros por tamanho, jogos, distribuição e sobras de programas desinstalados
- [ ] Programas desatualizados com WinGet
- [ ] Otimização do Windows, aplicativos em repouso e lista do que pode fechar ao jogar
- [ ] Diário do PC e crescimento do armazenamento
- [ ] Game Boost: restauração depois da partida (o relatório saiu na beta.12)
- [ ] Automação e notificações por categoria
- [ ] Caixa-preta, central de reparo, drivers e saúde dos discos
- [ ] Intensidade da análise configurável

## 1.0: demais itens

- [ ] Otimização do Windows com um clique: energia, aplicativos em segundo plano, inicialização e notificações, com estado original registrado no T9Recovery
- [x] CS2 Boost: diagnóstico, benchmark, teste A/B, perfis e restauração após falha (beta.20, [detalhes](docs/CS2-BOOST.md)). Falta medir com o jogo de verdade
- [x] GPU Boost: limite de FPS automático, calibração, rede e volta ao original (beta.44 e beta.45, [detalhes](docs/GPU-BOOST.md)). Falta validar no CS2 o limite gravado antes da abertura
- [ ] Perfis Gaming, Developer, Productivity e Balanced
- [ ] Regras de limpeza para ChatGPT, Steam, Epic Games, Battle.net, Photoshop e Illustrator, após confirmar as pastas de cada versão
- [ ] Análise de resíduos do registro, somente leitura, com backup por chave
- [ ] Gerenciamento de RAM com lista de aplicativos que podem ser fechados ao jogar

## 2.0: recursos avançados

- [x] Captura com PresentMon: FPS médio, 1% low, 0,1% low e picos de frametime por partida, no painel flutuante e em Desempenho
- [ ] Benchmark com medições equivalentes e comparação antes e depois
- [ ] Perfis por jogo
- [ ] Drivers, aplicativos, inicialização, processos e serviços
- [ ] Limpezas programadas, perfis personalizados e relatórios

## 3.0: recursos especializados

- [ ] Diagnóstico de BIOS: XMP/EXPO, Resizable BAR, TPM e virtualização
- [ ] Rede e latência
- [ ] Utilitários: SFC, DISM, CHKDSK e TRIM
- [ ] Automação avançada

## Problemas e limitações conhecidos

- Sem certificado de assinatura de código: o SmartScreen avisa na primeira execução.
- A temperatura do processador depende do driver PawnIO, instalado só quando o usuário pede. Sem ele, o painel oferece **ver °C**.
- Limites térmicos da AMD só para modelos confirmados; ampliar a tabela quando houver acesso às especificações.
- O painel não aparece em tela cheia exclusiva.
- Em muitos computadores o Windows não atualiza a data de último acesso. Nesse caso a confiança do item é menor e a interface informa.
- Windows Glass: impacto na placa de vídeo e convivência com anticheats não foram medidos. O menu de contexto novo do Windows 11 não é alterado.
- A quarentena no mesmo disco do Windows não libera espaço até a exclusão definitiva.

## Decisões técnicas

| Decisão | Motivo |
| --- | --- |
| .NET 10 LTS, WPF e publicação independente | Nativo, sem navegador embarcado e sem dependências para instalar |
| Assinatura por GitHub Artifact Attestations (Sigstore) | Não existe chave privada para vazar; a identidade é o próprio workflow de publicação |
| Processo administrativo separado e de vida curta | O aplicativo principal nunca roda como administrador |
| Diário SQLite gravado antes de cada movimento | Uma queda de energia nunca deixa um arquivo sem registro |
| Recibo JSON ao lado de cada item da quarentena | A quarentena pode ser reconstruída mesmo sem o banco de dados |
| Windhawk baixado sob demanda, em modo portátil e com hashes fixos | GPL-3.0 sem redistribuição, sem serviço, sem administrador e sem aceitar um arquivo trocado |
| Widgets nativos em vez do Rainmeter | Sem outro programa aberto e sem ler os sensores duas vezes |
| Cursores desenhados no próprio projeto | Nenhuma licença de terceiros, e nada da Apple |
| Open-Meteo para a previsão, com a cidade reconhecida pelo Windows ou escolhida | Gratuito, sem chave e sem cadastro; pedido pelo dono do projeto |
| Parar o motor do Windows Glass durante jogos | Nenhum código dele fica em execução ao lado do anticheat |
| Caches de shaders fora do catálogo | Apagá-los causa travamentos em jogos até a reconstrução |
| Prioridade de disco de fundo somente nas análises | Movimentos pedidos pelo usuário precisam terminar rápido |
