# Atualizações

## Para quem usa

O T9Boost consulta o GitHub ao abrir e a cada 12 horas. Em **Configurações** você escolhe entre verificar só quando pedir, ser avisado ou baixar automaticamente. A instalação sempre pede confirmação.

Você pode atualizar com um jogo aberto. O jogo não é tocado: o T9Boost fecha, atualiza sem mostrar janela e volta na bandeja. O painel e a medição de FPS param por alguns segundos, e a partida fica registrada em duas partes. A verificação automática espera o jogo fechar.

Se a nova versão não conseguir abrir duas vezes seguidas, o T9Boost oferece a volta para a anterior, usando o instalador guardado neste computador. Você também pode escolher uma versão em **Atualizações > Outras versões**.

## Como a autenticidade é comprovada

Cada release tem três arquivos: o instalador, o manifesto `t9boost-update.json` e a atestação `t9boost-attestation.json`.

1. O workflow de publicação recebe do GitHub uma identidade de poucos minutos e, com ela, um certificado do Sigstore. Não existe chave privada guardada em lugar nenhum.
2. O instalador e o manifesto são assinados, e a assinatura entra em um registro público de transparência.
3. O aplicativo confere a cadeia do certificado com uma raiz embutida, o registro de transparência, o workflow, a tag, os identificadores do repositório e do dono, e os hashes.
4. Só então o instalador é executado. O arquivo fica aberto contra alterações entre a conferência e a execução.

Antes de publicar, o pipeline roda este mesmo verificador. Se ele recusar, a versão não sai. Depois, parte da versão anterior e repete o caminho do aplicativo. Se ela não encontrar ou não comprovar a nova, a publicação é recolhida. Etapas em [PUBLICACAO.md](PUBLICACAO.md).

## Conferir manualmente

Com o [GitHub CLI](https://cli.github.com):

```bash
gh attestation verify T9Boost-Setup.exe --repo restrit0/t9boost
```

## SmartScreen

A atestação comprova a origem para o T9Boost, mas o Windows só reconhece certificados de assinatura de código, que são pagos. Por isso o SmartScreen avisa na primeira execução e o Controle de Conta de Usuário mostra "Editor desconhecido".

## Raiz de confiança

A raiz do Sigstore embutida em `src/T9Boost.Core/Updates/sigstore-trusted-root.json` precisa ser atualizada se o Sigstore trocar suas autoridades. Um certificado de uma raiz desconhecida é recusado: a consequência é a atualização parar com um aviso, nunca aceitar algo indevido.
