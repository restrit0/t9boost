# Cursor do mouse

Seis estilos, importação de `.cur` e `.ani`, tamanho e um cursor para cada situação, em **Aparência > Cursor**. Vem desligado.

## Estilos

| Estilo | Origem |
| --- | --- |
| Windows 11 | Os arquivos que já vêm com o Windows |
| Estilo macOS, Dark, Light, Minimalista e T9 | Desenhados para o T9Boost, em `CursorArt.cs` |

Nenhum pacote de terceiros é usado ou distribuído. O estilo macOS só lembra a aparência: não contém nenhum arquivo da Apple. Os cursores de carregamento são animados, e os demais, estáticos. Cada arquivo traz de 32 a 128 pixels (96 nos animados). Acima disso, o Windows amplia o desenho e ele perde nitidez.

## Como funciona

- O T9Boost grava os mesmos valores do Painel de Controle, em `HKCU\Control Panel\Cursors`, e pede ao Windows que os releia. Não precisa de administrador, e nada fica aberto: ao reiniciar, é o Windows que carrega os cursores.
- **Ver** mostra o estilo sem mudar nada. **Aplicar** confere cada arquivo, troca e lê de volta. Se o Windows não confirmar, o ponteiro anterior volta.
- São 17 situações, como seleção, link, texto, carregamento e redimensionamento. Cada uma aceita outro estilo ou um arquivo seu.
- Um arquivo importado é conferido e copiado para `%LocalAppData%\T9Boost\Cursores`. O original não é tocado. Limite: 8 MB.

## Tamanho

É a escala de 1 a 15 das Configurações do Windows. Para mudar na hora, o T9Boost usa a mesma chamada das Configurações, que a Microsoft não documenta. Se uma versão futura do Windows deixar de aceitá-la, o tamanho passa a valer na próxima entrada. **Ainda não confirmado**: na máquina de testes, o Windows aceitou o pedido de 80 pixels, mas continuou informando 32. Pode ser que o tamanho só mude ao entrar de novo no Windows.

## Desfazer

**Restaurar cursor original**, **Desativar tudo** e o **T9Recovery** devolvem os arquivos, o esquema e o tamanho de antes da primeira troca. Desinstalar o T9Boost também. Se você trocar o ponteiro por outro lugar depois, a página avisa, e essa escolha passa a ser o original na próxima aplicação.

## Limites

- Programas e jogos com cursor próprio, como o CS2, continuam com o deles.
- Um tema do Windows que inclui cursores pode trocá-los.
- A tela de entrada do Windows não usa os cursores do usuário.

## Conferir no seu computador

1. Aplique o estilo T9 e passe o mouse sobre um link, um texto e a borda de uma janela.
2. Mude o tamanho e clique em **Aplicar**.
3. Reinicie o computador: o cursor deve continuar.
4. Clique em **Restaurar cursor original**.
