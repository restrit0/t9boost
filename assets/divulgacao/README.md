# Vídeo de divulgação

`t9boost-twitch-1080x300.mp4`: 1080 × 300, 20 segundos, 30 FPS, H.264, sem áudio, em loop contínuo.

## No OBS

Fontes > **+** > **Fonte de mídia** > escolha o arquivo e marque **Loop**. Mantenha a proporção ao reduzir: os títulos foram conferidos a 480 pixels de largura.

## O que aparece

- Um plano só, conduzido pelo cursor do estilo "T9" do próprio aplicativo, gerado por `CursorArt`. Fundo claro e só títulos, sem subtítulos, a pedido do dono em 26/12/2026.
- Botões, textos, ícones e o painel flutuante são da interface real da `0.1.0-beta.23` no tema claro, capturados em 3x pelo próprio aplicativo na máquina de testes. Eles foram recortados e reorganizados para o formato. A chave, os cartões de vidro, o sinal de concluído e as palavras CPU, GPU e RAM são desenhados no filme.
- Os 328 MB limpos são uma limpeza de verdade nessa máquina, com o antes e o depois.
- O painel aparece sem jogo aberto. A leitura feita com o programa de teste do projeto não foi usada, porque não representa um jogo. Por isso o vídeo não mostra FPS nem graus.
- O termômetro repete a geometria de `Controls/Overlay.cs` e os quatro níveis do painel.

## Gerar de novo

Requer Node com Playwright, Python com NumPy e Pillow, e FFmpeg.

```bash
assets/divulgacao/fonte/exportar.sh assets/divulgacao/t9boost-twitch-1080x300.mp4
```

Textos e tempos ficam em `fonte/index.html`; as telas, em `fonte/ui`. A fonte dos títulos é a Inter, sob a licença SIL OFL 1.1.
