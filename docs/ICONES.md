# Ícones do Windows

Um clique em **Aparência > Ícones** troca os ícones do Windows por outros, no estilo do macOS. Outro clique devolve os originais. Vem desligado.

## O que muda

| Item | Onde aparece |
| --- | --- |
| Este Computador, Lixeira vazia e cheia, sua pasta, Rede, Painel de Controle, Início | Área de trabalho e Explorador |
| Área de Trabalho, Documentos, Downloads, Imagens, Músicas e Vídeos | Explorador |
| Discos do Windows, outros discos e pen drives | Explorador |
| Texto, imagens, áudio, vídeo, compactados, código, configuração, comandos e sistema | Arquivos que abrem no próprio Windows |

**Os ícones dos seus programas não mudam**, nem os dos arquivos que abrem neles: um `.jpg` que abre no Photoshop continua com o ícone do Photoshop. A lista completa está em `IconCatalog.cs`.

Os desenhos foram feitos para o T9Boost, em `assets/icones/gerar.js`. São só inspirados no macOS: nenhum arquivo da Apple ou de terceiros é usado. Cada ícone traz dez tamanhos, de 16 a 256 pixels.

## Como funciona

- O T9Boost grava os valores em que o próprio Windows procura os ícones, só no registro do seu usuário (`HKCU`). Não precisa de administrador e nenhum arquivo do Windows é tocado.
- Os desenhos ficam em `%LocalAppData%\T9Boost\Icones`. Depois da troca é o Windows que os mostra, inclusive ao reiniciar: nada fica aberto por causa deles.
- O valor de antes é guardado antes de cada mudança, e a troca é lida de volta. Se o Windows não confirmar, tudo volta ao que era.
- Com os ícones trocados, um disco novo recebe o dele quando o T9Boost abre.

## Desfazer

**Voltar aos originais**, **Desativar tudo** e o **T9Recovery** devolvem exatamente o que havia. Desinstalar o T9Boost também. Um ícone que outro programa trocou depois do T9Boost é uma escolha mais nova e fica como está.

## Limites

LIMITES

## Conferir no seu computador

1. Em **Aparência > Ícones**, clique em **Trocar todos**. Confira a área de trabalho, Este Computador e a Lixeira, vazia e cheia.
2. Reinicie. Os ícones devem continuar.
3. Clique em **Voltar aos originais** e confira de novo.
