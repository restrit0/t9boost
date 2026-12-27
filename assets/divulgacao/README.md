# Vídeo de divulgação

`t9boost-twitch-1080x300.mp4`: 1080 × 300, 20 segundos, 30 FPS, H.264, sem áudio, em loop contínuo.

## No OBS

Fontes > **+** > **Fonte de mídia** > escolha o arquivo e marque **Loop**. Mantenha a proporção ao reduzir: os títulos foram conferidos a 480 pixels de largura.

## O que aparece

- Uma pergunta, um clique, uma resposta: "PC cheio?" vira "Limpo.", "Windows pesado?" vira "Otimizado.", "Travando?" abre FPS, CPU, GPU e RAM, e "Esquentando?" vira "Você vê na hora.". A marca é só mais uma palavra da conversa.
- O ponto azul nunca some. Ele é o ponto da interrogação, o botão, o ponto final, o bulbo do termômetro e o ícone do T9Boost, e salta de uma cena para a outra. Não há abertura nem encerramento: o arquivo começa no meio da primeira cena, com tudo em movimento.
- Os botões, os nomes dos arquivos, os 328 MB, os alertas de temperatura e a janela do aplicativo são recortes da interface real da `0.1.0-beta.23` no tema claro, capturados na máquina de testes. O cursor é o do estilo "T9", gerado por `CursorArt`.
- Os cartões FPS, CPU, GPU e RAM, o traço embaixo deles e o termômetro são desenhados no filme e não representam uma medição. O vídeo não mostra números de FPS nem de temperatura e não promete ganho de FPS.

## Gerar de novo

Requer Node com Playwright, Python com NumPy e Pillow, e FFmpeg.

```bash
assets/divulgacao/fonte/exportar.sh assets/divulgacao/t9boost-twitch-1080x300.mp4
```

Textos e tempos ficam em `fonte/index.html`; as telas, em `fonte/ui`. A fonte dos títulos é a Inter, sob a licença SIL OFL 1.1.
