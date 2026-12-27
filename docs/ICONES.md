# Ícones do Windows

Um clique em **Aparência > Ícones** troca os ícones do Windows por outros, no estilo do macOS. Outro clique devolve os originais. Vem desligado.

## O que muda

| Item | Onde aparece |
| --- | --- |
| Este Computador, Lixeira vazia e cheia, sua pasta, Rede, Painel de Controle, Início | Área de trabalho e Explorador |
| Discos do Windows, outros discos e pen drives | Explorador |
| Pastas comuns, Área de Trabalho, Documentos, Downloads, Imagens, Músicas e Vídeos, com o Windows Glass ligado | Área de trabalho e Explorador |
| Explorador de Arquivos, com o Windows Glass ligado | Barra de tarefas |
| Texto, imagens, áudio, vídeo, compactados, código, configuração, comandos e sistema | Arquivos que abrem no próprio Windows |

**Os ícones dos seus programas não mudam**, nem os dos arquivos que abrem neles: um `.jpg` que abre no Photoshop continua com o ícone do Photoshop. A lista completa está em `IconCatalog.cs`.

Os desenhos foram feitos para o T9Boost, em `assets/icones/gerar.js`. São só inspirados no macOS: nenhum arquivo da Apple ou de terceiros é usado. Cada ícone traz dez tamanhos, de 16 a 256 pixels.

## Como funciona

- O T9Boost grava os valores em que o próprio Windows procura os ícones, só no registro do seu usuário (`HKCU`). Não precisa de administrador e nenhum arquivo do Windows é tocado.
- Os desenhos ficam em `%LocalAppData%\T9Boost\Icones`. Depois da troca é o Windows que os mostra, inclusive ao reiniciar: nada fica aberto por causa deles.
- As pastas usam o módulo **Resource Redirect 1.3** do Windhawk, que já roda com o Windows Glass. Ele recebe uma biblioteca só de ícones, sem nenhum código, montada no seu computador (`IconLibrary.cs`), e entra apenas em `explorer.exe`. O ícone do Explorador na barra vem de uma segunda biblioteca igual, no lugar do que existe em `explorer.exe`; o arquivo do Windows não é tocado. A parte dele que baixa temas da internet fica desligada, sem tema escolhido.
- Ao trocar e ao voltar, o T9Boost apaga a memória de ícones do Windows (`iconcache_*.db`) e a de miniaturas (`thumbcache_*.db`), em que ficam as pastas com o desenho antigo, e reinicia o Explorador. O Windows refaz as duas sozinho. As de fotos e vídeos são refeitas conforme você abre as pastas, e nenhum arquivo seu é tocado.
- O valor de antes é guardado antes de cada mudança, e a troca é lida de volta. Se o Windows não confirmar, tudo volta ao que era.
- Se uma atualização do T9Boost traz um desenho novo dessas bibliotecas, a barra recarrega uma única vez na primeira abertura, nunca durante um jogo ou uma cópia.
- Com os ícones trocados, um disco novo recebe o dele quando o T9Boost abre.

## Desfazer

**Voltar aos originais**, **Desativar tudo** e o **T9Recovery** devolvem exatamente o que havia. Desinstalar o T9Boost também. Um ícone que outro programa trocou depois do T9Boost é uma escolha mais nova e fica como está.

## Limites

- **Pastas**: o Windows não tem um ajuste para elas. O desenho é entregue ao Explorador por um módulo do Windhawk, então elas só mudam com o **Windows Glass** ligado, e voltam ao original quando ele é desligado. Com o Windhawk instalado como programa, elas não mudam. A página avisa quando ficaram de fora. Na coluna da esquerda do Explorador valem os mesmos desenhos, em tamanho pequeno.
- **Pastas que você já personalizou**, com um ícone seu, ficam com ele.
- **Prévia dentro das pastas**: com as pastas trocadas, a pasta comum deixa de mostrar a prévia do que tem dentro.
- **A barra some por alguns segundos** ao trocar e ao voltar, porque o Explorador recarrega. As pastas abertas são abertas de novo. A troca espera você fechar o jogo e o fim de uma cópia de arquivos.
- Se o Windows refizer sozinho a memória de ícones antes de o Windows Glass começar, as pastas podem voltar a ser as amarelas. Voltar aos originais e trocar de novo resolve.
- Programas da loja e os seus programas têm ícones próprios e não mudam.

## Conferir no seu computador

1. Em **Aparência > Ícones**, clique em **Trocar todos**. A barra some e volta em alguns segundos. Confira a área de trabalho, Este Computador, uma pasta comum e a Lixeira, vazia e cheia.
2. Reinicie. Os ícones devem continuar.
3. Clique em **Voltar aos originais** e confira de novo.
