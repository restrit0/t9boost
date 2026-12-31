# Regras permanentes do T9Boost

Leia antes de alterar qualquer coisa. Situação e próximas etapas em [ROADMAP.md](ROADMAP.md).

## Projeto

- Nome oficial: **T9Boost**. Central de recuperação: **T9Recovery**. Instalador: **T9Boost-Setup.exe**.
- Slogan: "Otimize seu PC. Eleve seu desempenho."
- Repositório: `restrit0/t9boost`. Branch principal: `main`. Idioma de tudo o que o usuário vê: português brasileiro.
- Objetivo: melhorar o desempenho do computador e a estabilidade do Counter-Strike 2 sem comprometer arquivos pessoais, aplicativos profissionais ou projetos.

## Infraestrutura

- Use somente GitHub, GitHub Actions, GitHub Releases, armazenamento local e Windows 11.
- **É proibido usar a Discloud**, hospedagem externa, servidores, banco de dados remoto, APIs pagas ou assinaturas.
- Única exceção, pedida pelo dono em 26/12/2026: a previsão do tempo consulta o Open-Meteo, gratuito e sem chave, com as coordenadas da cidade e nada mais. Desde 27/12/2026, também a pedido, a cidade é reconhecida pela localização do Windows, com a permissão que ele pede; nunca por serviço de localização por IP. A posição exata não é enviada, guardada nem registrada. Regras em [docs/WIDGETS.md](docs/WIDGETS.md#previsão-do-tempo-e-privacidade).
- Não altere outros repositórios ou projetos.

## Identidade visual

- Escuro por padrão, claro opcional. Preto e grafite, texto branco, azul elétrico `#2B8CFF` para destaque.
- Verde para saudável, amarelo para atenção, vermelho para crítico. A cor nunca é a única indicação.
- Cores somente por chaves de `Themes/Dark.xaml` e `Themes/Light.xaml`; estilos em `Themes/Controls.xaml`.
- Marca e ícones próprios em `assets/`. Nada do TogsBoost pode ser copiado.
- Animações curtas, que respeitam a opção do Windows de reduzir animações.

## Arquitetura

- `T9Boost.Core` não depende do Windows e concentra as regras. `T9Boost.Windows` fala com o sistema. `T9Boost.App` é a interface. `T9Boost.Elevado` executa operações administrativas. Detalhes em [ARCHITECTURE.md](ARCHITECTURE.md).
- Não use Electron, navegador embarcado, drivers próprios nem serviços permanentes. O PawnIO de `CpuDriver` é o único driver que o T9Boost instala: a pedido do usuário, com versão, hash e assinatura fixados, sem redistribuir e com remoção só do que ele instalou. Regras em [docs/PAINEL-FLUTUANTE.md](docs/PAINEL-FLUTUANTE.md).
- Rust (`src/T9Boost.Motor`) só em novidades que pesem no desempenho, com ganho medido. Por decisão do dono em 28/12/2026, o que já funciona não é migrado. Medidas em [docs/MOTOR-NATIVO.md](docs/MOTOR-NATIVO.md).
- O aplicativo principal nunca pede administrador. Operações elevadas são valores de `ElevatedOperation`, sem caminhos ou comandos recebidos por parâmetro. Única exceção ao aviso do Windows, autorizada pelo dono em 25/12/2026: a leitura `CpuSensors`, pela tarefa de `SensorTask` e pelo iniciador nativo `T9Boost.Leitor`. A autorização é pedida uma vez e guardada, também pelo instalador, para quem já ativou a leitura; quem escolheu "Voltar a avisar" é respeitado, e o início sozinho segue `CpuStartPolicy`. Não a estenda a outra operação; limites em [docs/PAINEL-FLUTUANTE.md](docs/PAINEL-FLUTUANTE.md).

## Segurança

- Nunca desative Defender, firewall, Windows Update, Secure Boot ou qualquer proteção. Nunca toque em anticheats, memória ou executáveis de jogos. Nunca use prioridade de tempo real.
- Nunca grave tokens, segredos ou chaves no repositório ou no executável.
- CPU Boost: só o plano de energia próprio do T9Boost é alterado, por `PowerProfileManager`. Nunca escreva em tensão, registradores do processador ou BIOS, nem cite caminhos de menu da BIOS sem a fonte do fabricante. Nenhum ajuste é dado como aplicado sem leitura de volta. Regras em [docs/CPU-BOOST.md](docs/CPU-BOOST.md).
- Fan Boost: ventoinhas só são escritas por `FanEngine`, no processo administrativo `FanControl`, sempre com o aviso do Windows, releitura, mínimos, proteção perto do limite, devolução à BIOS e o vigia `FanGuardian`. Nunca controle bombas, altere tensão ou modo PWM/DC, nem escreva em controlador que a biblioteca não reconheça. Regras em [docs/FAN-BOOST.md](docs/FAN-BOOST.md).
- CS2 Boost: só configurações que o menu do jogo oferece, com o jogo fechado, cópia, registro e releitura, por `Cs2SettingsManager`. Nunca abra o processo do jogo para leitura ou escrita, nem altere resolução, sombras dinâmicas para menos, parâmetros de inicialização ou o cache de shaders. Uma mudança só é dada como ganho depois do teste A/B de `Cs2Judge`. Regras em [docs/CS2-BOOST.md](docs/CS2-BOOST.md).
- GPU Boost: só a taxa máxima de quadros do perfil do CS2 no driver da NVIDIA, por `GpuLimitManager` e `NvidiaLimiter`, com registro, releitura e volta ao original. Nunca o perfil global, clocks, voltagem ou energia. Vem desligado, usa os sensores existentes e não dá um limite como obedecido sem o FPS medido. Regras em [docs/GPU-BOOST.md](docs/GPU-BOOST.md).
- Sem ajustes de registro genéricos, limpeza agressiva de RAM, placebo ou promessa de FPS.
- Windows Glass: o Windhawk é a única exceção a carregar código em outros processos, só nos da lista `GlassCatalog.Processes` e nunca em jogos, Steam ou anticheats. Vem desligado, para durante jogos e nunca é redistribuído. Trocar versão exige novos hashes, a revisão do código-fonte dos módulos e o ciclo de `tests/glass`. O módulo do zoom é compilado de `src/T9Boost.Barra` por `compilar.sh`; nunca envie um arquivo que não saia desse código. Regras em [docs/WINDOWS-GLASS.md](docs/WINDOWS-GLASS.md).
- Widgets: janelas do próprio T9Boost, sempre atrás dos programas, sem navegador embutido, sem novo leitor de sensores e sem leitura quando cobertos ou durante jogos. Regras em [docs/WIDGETS.md](docs/WIDGETS.md).
- Janelas de pastas: acompanham a opacidade, o desfoque e a cor da barra por `FolderGlass`, que só pede a cor ao Windows e só nas janelas que o módulo do Explorador marcou. Nada novo entra no Explorador, e não há consulta em intervalos. Regras em [docs/WINDOWS-GLASS.md](docs/WINDOWS-GLASS.md#janelas-de-pastas).
- Painel flutuante e vidro: o fundo vem de `PanelFill`, a partir das preferências da barra, sem ajuste próprio, sem captura de tela e sem consulta em intervalos. Um véu leve e um contorno fino o mantêm visível sobre qualquer fundo. Só o fundo muda; tamanho, posição e textos, nunca. Regras em [docs/WINDOWS-GLASS.md](docs/WINDOWS-GLASS.md#painel-flutuante).
- O macOS Experience foi retirado a pedido do dono em 26/12/2026. Não o traga de volta sem um novo pedido.
- Ícones: só por `IconManager`, com a lista fechada de `IconCatalog` e valores do registro do próprio usuário. As pastas são a única exceção: vão por um módulo do Windows Glass, só no Explorador. O Explorador só é recarregado (`ExplorerReload`) depois de um clique, ou uma única vez na abertura que se segue a uma atualização com desenho novo, e nunca durante um jogo ou uma cópia. Os ícones dos programas do usuário nunca mudam. Os desenhos são do projeto (`assets/icones/gerar.js`), sem nada da Apple. Regras em [docs/ICONES.md](docs/ICONES.md).
- Menu Iniciar: os cinco menus são janelas do T9Boost, abertas por `StartTrigger` no próprio processo, sem módulo no Explorador nem mudança no registro. O original sempre responde a `Ctrl+Esc`, durante jogos, com o T9Boost fechado e quando a interface não responde. Nenhuma tecla além da Windows pode ser guardada ou registrada, e desligar nunca força o fechamento de programas. Regras em [docs/MENU-INICIAR.md](docs/MENU-INICIAR.md).
- Cursor: só por `CursorManager`, com os valores do Painel de Controle do usuário, sem processo aberto. Estilos novos são desenhados no projeto ou têm licença livre registrada em `AVISOS-DE-TERCEIROS.md`. Regras em [docs/CURSOR.md](docs/CURSOR.md).
- Nada de dados fictícios: uma leitura que falha aparece como não disponível.

## Proteção de arquivos

- Todo movimento passa por `FileOperationService`. Não use `File.Move` ou `File.Delete` em arquivos do usuário em nenhum outro lugar.
- `ProtectionPolicy` decide o que é protegido e é reavaliada imediatamente antes de cada operação. Na dúvida, proteja.
- Arquivos pessoais só saem do lugar após confirmação explícita. Idade nunca justifica exclusão sozinha.
- A limpeza só alcança pastas do `CleaningCatalog`. Uma regra nova exige documentação em [docs/REGRAS-DE-LIMPEZA.md](docs/REGRAS-DE-LIMPEZA.md) e testes.
- `DevelopmentResidues` é a única exceção à proteção de projetos: lista fechada de pastas recriáveis, com prova ao lado, nunca em projetos alterados nos últimos 30 dias. Regras em [docs/ANALISE.md](docs/ANALISE.md).
- Desinstalar é sempre abrir o desinstalador oficial. Falta de registro de uso nunca é apresentada como falta de uso.
- Ajustes de configuração passam por `ChangeStore`, que guarda o valor original antes da mudança.
- Toda alteração nova precisa registrar o estado original e poder ser desfeita no T9Recovery, ou avisar claramente que não pode.

## Testes

- Testes destrutivos usam somente a `Sandbox`. Nunca use arquivos reais.
- Nada é publicado com teste reprovado ou ignorado no pipeline. Não desative testes para passar.
- O pipeline escolhe sozinho entre **Fast Build**, **Smart Build** e **Safe Build**, pelo risco dos arquivos alterados desde a última versão publicada (`tools/pipeline/plano.py` e `regras.json`). Não pergunte ao dono qual usar. Na dúvida, o nível sobe; ele nunca é baixado à mão. Regras em [docs/PUBLICACAO.md](docs/PUBLICACAO.md).
- Um arquivo novo sem regra é tratado como crítico. Só lhe dê um nível menor em `regras.json` se ele não tocar em processador, placa de vídeo, temperatura, ventoinhas, drivers, BIOS, registro, serviços, administrador, limpeza, exclusão, instalação, atualização ou dados do usuário.
- Todo grupo novo de `SelfTest.Steps` ou etapa nova de `tests/glass` entra também em `regras.json`; sem isso, a prova da classificação reprova.
- Tempo é meta, nunca motivo para pular um teste. Repita uma parte reprovada só quando a falha for da máquina; a mesma falha duas vezes é um defeito.
- O que depende do computador do usuário fica listado em [TESTING.md](TESTING.md) e não é dado como aprovado.

## Publicação e atualizações

1. Atualize `<Version>` em `Directory.Build.props`, a única fonte da versão.
2. Descreva a versão em `CHANGELOG.md`, com o título `## <versão>`.
3. Envie o commit com `[publicar]` na mensagem. Com a CI aprovada, `versionar.yml` avança a `main` e cria a tag `v<versão>`, e `release.yml` assina, verifica, publica e confere o instalador que a CI aprovou nesse mesmo commit. Se o commit alterar os workflows, leve-o à `main` à mão depois da aprovação.
4. Acompanhe com `python3 tools/pipeline/acompanhar.py HEAD --esperar` e confirme que o instalador existe no release antes de dizer que a versão foi publicada.
5. Não pergunte se pode publicar: o dono do projeto autorizou de forma permanente em 24/12/2026. Com os testes aprovados, publique, confira o instalador e só então avise que já dá para atualizar, com notificação quando houver esse recurso.
6. No aviso, informe versão, modo, compilação, testes, publicação e tempo total, só com o que o acompanhamento mostrou. Nada de porcentagem, previsão ou resultado inventado.

Versões com sufixo, como `-beta.1`, saem como preliminares. Não renomeie `release.yml`, o repositório nem os arquivos do release: a identidade verificada pelo aplicativo depende deles. Para voltar ao processo anterior, siga [docs/PUBLICACAO.md](docs/PUBLICACAO.md#voltar-ao-processo-anterior).
