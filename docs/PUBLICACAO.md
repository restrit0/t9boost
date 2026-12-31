# Publicação

Da mudança pronta à atualização disponível, sem etapas manuais. O pipeline decide sozinho quanto testar, compila uma vez só e testa em várias máquinas ao mesmo tempo os mesmos arquivos que vão para o usuário.

## Os três modos

| Modo | Quando | O que roda |
| --- | --- | --- |
| **Fast Build** | Textos, cores, espaçamentos, imagens e documentação | Compilação, todos os testes do núcleo e do Windows, instalador, abertura e todas as páginas do aplicativo publicado, consumo e a tela alterada |
| **Smart Build** | Funções da interface, menus, animações, vidro, painel, widgets | O mesmo, mais a parte alterada e tudo o que depende dela, no Windows Server e no Windows 11 |
| **Safe Build** | Processador, placa de vídeo, ventoinhas, sensores, drivers, registro, energia, limpeza, arquivos, instalador, atualização, administrador e o próprio pipeline | Tudo |

Quem escolhe é `tools/pipeline/plano.py`, com as regras de `tools/pipeline/regras.json`:

1. Compara o commit com a **última versão publicada**, e não com o commit anterior. Nada fica sem teste por ter passado em um commit do meio.
2. Cada arquivo recebe o risco da primeira regra que combinar. **Arquivo sem regra é crítico.**
3. Uma tela só é "aparência" se os elementos com ligação, comando, nome ou comportamento forem os mesmos antes e depois. Um código da interface só é "texto" se nada além de frases mudou.
4. Quem usa o que mudou, direta ou indiretamente, entra nos testes. Se um componente crítico depende dela, o nível sobe para Safe Build. Uma tela que só mostra esse componente é testada sem subir o nível.
5. Sem uma bateria completa aprovada nos últimos 8 dias, a próxima mudança também é Safe Build. `completa.yml` roda essa bateria toda segunda-feira.

O nível nunca pode ser baixado à mão. Para subir, escreva `[completo]` na mensagem do commit. As provas dessas regras rodam no começo de toda execução.

Ver o plano sem enviar nada:

```bash
python3 tools/pipeline/plano.py --base v0.1.0-beta.30
```

## Publicar

1. Atualize a versão em `Directory.Build.props` e descreva-a em `CHANGELOG.md`.
2. Envie o commit com `[publicar]` na mensagem.

O resto acontece sozinho:

- `ci.yml` classifica, compila e testa. O trabalho **Aprovar** só passa com todas as partes do plano aprovadas.
- `versionar.yml` avança a `main` até esse commit, sem sobrescrever nada, cria a tag e chama a publicação.
- `release.yml` assina o instalador já testado, confere, publica como rascunho e só então revela. Depois baixa pelo link público e refaz o caminho do aplicativo: a versão anterior precisa encontrar, baixar e comprovar a nova. Se algo falhar, a versão é recolhida e a anterior continua valendo.

Quando o commit altera os próprios workflows, o GitHub não aceita que um workflow avance a `main`. Nesse caso, depois da aprovação:

```bash
git push origin HEAD:main
```

## Acompanhar

```bash
python3 tools/pipeline/acompanhar.py HEAD --esperar
```

Mostra versão, modo, etapa, partes aprovadas e tempo, só com o que o GitHub informa. O resumo de cada execução no GitHub traz o mesmo.

Se uma parte falhar por um problema da máquina, e não do T9Boost, repita só ela, em **Re-run failed jobs**: o aplicativo compilado é reaproveitado. Uma versão recolhida fica como rascunho e não é repetida: a próxima sai com um número novo. A mesma prova reprovada duas vezes é um defeito.

## Proteções

- Uma publicação por vez, e nenhuma é interrompida. Um commit novo cancela só os testes do anterior.
- Os pacotes guardados entre execuções valem enquanto as versões travadas não mudarem, e os hashes são conferidos sempre. Nada compilado é guardado de um commit para outro.
- PresentMon, Inno Setup, PawnIO e Windhawk são baixados da fonte oficial, com hash fixado, a cada uso.
- As versões anteriores continuam nos releases, e o aplicativo volta para elas em **Atualizações > Outras versões**.

## Voltar ao processo anterior

O processo usado até a beta.30 está guardado na tag dela e continua compatível: os testes, sem escolher partes, rodam inteiros e em sequência.

```bash
git checkout v0.1.0-beta.30 -- .github/workflows && git rm -q --ignore-unmatch -f .github/workflows/completa.yml
```

Depois é só enviar o commit e, com os testes aprovados, levar à `main`.
