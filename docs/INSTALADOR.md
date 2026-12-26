# Instalador

`T9Boost-Setup.exe` é gerado com o Inno Setup a partir de `installer/T9Boost.iss`.

- Exige Windows 11 (compilação 22000 ou mais recente) de 64 bits.
- Leva o .NET junto. Nada mais precisa ser instalado.
- Instala em `C:\Program Files\T9Boost` ou na pasta escolhida, com ícones no Menu Iniciar e, se você quiser, na Área de Trabalho.
- Oferece abrir o T9Boost e o painel flutuante com o Windows, marcado por padrão.
- Confere o espaço em disco e desfaz a cópia se for cancelado.

## Atualização por cima

Se o T9Boost estiver aberto, o instalador pede que ele feche e espera até 30 segundos. Se houver uma operação em andamento, a instalação para sem alterar nada. Pasta, atalhos, configurações, histórico e quarentena são mantidos.

Quando a atualização parte do próprio T9Boost, ele continua aberto até você responder ao aviso do Windows e **sempre volta a abrir** no fim, mesmo que a instalação falhe. Quem o abre é o Explorador, para ele não herdar os direitos de administrador do instalador. Com um jogo aberto, ele volta na bandeja.

## Desinstalação

Configurações e histórico só são removidos se você confirmar. **A quarentena nunca é removida**: restaure ou exclua os itens antes, ou reinstale o T9Boost depois para recuperá-los.

Se a desinstalação for autorizada com a senha de outra conta, a opção de abrir com o Windows pode ficar registrada na sua conta. Ela aponta para um arquivo inexistente e não tem efeito.

## Linha de comando

| Opção | Efeito |
| --- | --- |
| `/VERYSILENT /SUPPRESSMSGBOXES /NORESTART` | Instala sem perguntas |
| `/DIR="C:\Pasta"` | Escolhe a pasta |
| `/TASKS="area,inicializacao"` | Marca as opções |
| `/LOG=arquivo` | Grava o registro da instalação |
