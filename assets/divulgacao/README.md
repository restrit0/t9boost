# Vídeo de divulgação

`t9boost-twitch-1080x300.mp4`: 1080 × 300, 20 segundos, 30 FPS, H.264, sem áudio, em loop contínuo.

## No OBS

Fontes > **+** > **Fonte de mídia** > escolha o arquivo e marque **Loop**. Mantenha a proporção ao reduzir: os títulos foram conferidos a 480 pixels de largura.

## O que aparece

- As telas são da interface real da `0.1.0-beta.23`, capturadas em 3x pelo próprio aplicativo na máquina de testes. Processador, memória, nota de saúde e espaço a liberar são leituras de verdade dessa máquina.
- A máquina de testes não tem sensores de placa de vídeo nem de temperatura, e o painel com números escolhidos pelo autoteste não foi usado. Por isso o vídeo não mostra FPS nem graus.
- Os termômetros repetem a geometria de `Controls/Overlay.cs` e as cores de `Themes/Dark.xaml`.

## Gerar de novo

Requer Node com Playwright, Python com NumPy e Pillow, e FFmpeg.

```bash
assets/divulgacao/fonte/exportar.sh assets/divulgacao/t9boost-twitch-1080x300.mp4
```

Textos e tempos ficam em `fonte/index.html`; as telas, em `fonte/ui`. A fonte dos títulos é a Inter, sob a licença SIL OFL 1.1.
