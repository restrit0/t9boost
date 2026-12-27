# Segurança

## Relatar um problema

Use [Security > Report a vulnerability](https://github.com/restrit0/t9boost/security/advisories/new) no GitHub. Não publique detalhes em uma issue antes da correção.

## O que o T9Boost garante

- **Privilégio mínimo.** O aplicativo roda como usuário comum. Operações administrativas abrem um processo separado, com aviso do Windows, que aceita somente operações enumeradas e identificadores de regras. Ele não recebe caminhos nem comandos.
- **Driver.** O único que o T9Boost instala é o PawnIO, para a temperatura do processador, e só quando você pede. Versão, endereço, SHA-256 e assinante são fixados no código; o arquivo é conferido em uma pasta em que só administradores escrevem. Detalhes em [docs/PAINEL-FLUTUANTE.md](docs/PAINEL-FLUTUANTE.md#temperatura-do-processador).
- **Escopo restrito.** Só pastas autorizadas são analisadas. Links simbólicos, junctions e pontos de montagem não são seguidos, e o caminho real é conferido antes de cada operação.
- **Sem perda silenciosa.** Arquivos do usuário vão para a quarentena com registro prévio. A restauração nunca sobrescreve.
- **Leitor de temperatura sem aviso.** Opcional. Uma tarefa do Windows, que só administradores alteram, abre apenas a leitura da temperatura, por um iniciador nativo que descarta o ambiente do usuário. Só é criada em Arquivos de Programas. Detalhes em [docs/PAINEL-FLUTUANTE.md](docs/PAINEL-FLUTUANTE.md#abrir-sem-o-aviso-do-windows).
- **Processador.** O CPU Boost só altera um plano de energia criado por ele, sem pedir administrador; se o Windows negar, nada muda. Não escreve em tensão, registradores nem BIOS, e o leitor de sensores continua somente leitura.
- **Ventoinhas.** O Fan Boost usa um processo administrativo próprio, sempre com o aviso do Windows, que aceita só pedidos enumerados e com limites conferidos. Fechar o T9Boost devolve o controle à BIOS e, se o processo cair, um segundo processo põe as ventoinhas em 100%. Detalhes em [docs/FAN-BOOST.md](docs/FAN-BOOST.md).
- **Cursores.** São gravados só para o usuário, sem administrador. Um arquivo importado é conferido byte a byte e aberto pelo Windows antes de ser usado, e nunca é executado.
- **Temas importados.** Um arquivo `.t9tema` só traz números e opções conhecidas, sempre levados para dentro dos limites. Nenhum caminho, endereço ou comando é lido dele.
- **Pesquisa.** O que é digitado não sai do computador. O histórico fica no banco local e pode ser desligado ou apagado.
- **Quarentena privada.** A pasta dá acesso somente ao usuário, ao sistema e aos administradores.
- **Sem telemetria.** As conexões são com o GitHub, por HTTPS, para consultar e baixar versões e, só se você ativar o Windows Glass, com o GitHub e `mods.windhawk.net` para baixar o Windhawk e os módulos. O módulo de altura da barra consulta os símbolos públicos do Windows em `ramensoftware.github.io` ou no servidor da Microsoft. Com a cidade da previsão reconhecida pelo Windows ou escolhida por você, as coordenadas da cidade, e o nome que você buscar, vão para o `open-meteo.com`. A sua posição exata não.
- **Downloads fixados.** O Windhawk e cada módulo, inclusive o do zoom, que vem dentro do aplicativo, só são usados se o SHA-256 for o que está no código do T9Boost; o instalador também precisa ter a assinatura digital do autor.
- **Registros sem dados sensíveis.** O nome do perfil é ocultado nos logs locais.

## Atualizações

A autenticidade vem de uma atestação do Sigstore emitida para o workflow `release.yml`, na tag da versão, deste repositório. O aplicativo confere a cadeia de certificados, o registro de transparência, a identidade e o hash antes de executar o instalador. Um checksum publicado ao lado do arquivo não seria suficiente, porque quem trocasse o instalador trocaria também o checksum. Detalhes em [docs/ATUALIZACOES.md](docs/ATUALIZACOES.md).

## Limitações

- O instalador e os executáveis não têm assinatura Authenticode, que exige um certificado pago. Por isso o SmartScreen avisa, e o aviso de administrador mostra "Editor desconhecido".
- Quem já controla a sua conta do Windows, ou é administrador do computador, pode alterar o T9Boost instalado. Isso vale para qualquer aplicativo.
- O Windows Glass funciona carregando módulos do Windhawk dentro do Explorador, do Menu Iniciar, da pesquisa e da central de notificações. Nenhum outro processo é alcançado, e o motor é encerrado durante jogos. Mesmo assim, um anticheat restritivo pode não aceitar programas desse tipo no computador; a decisão é sua, e ele vem desligado.
- A segurança das atualizações depende da conta do GitHub que publica. Mantenha a verificação em duas etapas ativa.

## Pipeline

- Permissão padrão somente de leitura. Só a `main` cria tags de versão, e só o job de publicação cria releases.
- Pull requests não recebem segredos. O projeto não usa segredos cadastrados.
- Ações fixadas por commit, pacotes com versões travadas e auditoria de vulnerabilidades que reprova a compilação.
