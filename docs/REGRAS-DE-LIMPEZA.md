# Regras de limpeza

A limpeza só alcança as pastas desta lista, definida em `src/T9Boost.Core/Cleaning/CleaningCatalog.cs`. Não existe varredura genérica.

"Segura" significa marcada por padrão. "Opcional" significa desmarcada, porque tem algum efeito perceptível.

## Windows

| Regra | O que remove | Idade mínima | Tipo |
| --- | --- | --- | --- |
| `user.temp` | `%TEMP%`, item por item | 1 hora | Segura |
| `windows.temp` | `Windows\Temp`, item por item | 1 hora | Segura, administrador |
| `user.reports` | `%LocalAppData%\CrashDumps` e relatórios WER do usuário | 7 dias | Segura |
| `windows.reports` | Relatórios WER em `ProgramData` | 7 dias | Segura, administrador |
| `windows.dumps` | `MEMORY.DMP`, `Minidump` e `LiveKernelReports` | 30 dias | Opcional, administrador |
| `windows.components` | Componentes substituídos, pelo DISM oficial | Definida pelo Windows | Opcional, administrador |
| `windows.update` | `SoftwareDistribution\Download` | 30 dias | Opcional, administrador |
| `gpu.installers` | `C:\NVIDIA` e `C:\AMD`, extraídos por instaladores de driver | 7 dias | Segura |
| `gpu.shaders` | Caches de shaders da NVIDIA, da AMD e do DirectX | 30 dias | Opcional |
| `user.webcache` | `INetCache` | 7 dias | Segura |
| `user.thumbnails` | `thumbcache_*.db` | Nenhuma | Opcional |
| `bin.empty` | Lixeira, pela API do Windows | Nenhuma | Opcional, irreversível |

## Aplicativos

Em navegadores e aplicativos baseados em Chromium, somente `Cache\Cache_Data`, `Code Cache` e `GPUCache`.

| Regra | Aplicativo | Tipo |
| --- | --- | --- |
| `app.chrome`, `app.edge`, `app.brave` | Google Chrome, Microsoft Edge e Brave, em cada perfil | Opcional |
| `app.firefox` | Firefox, somente `cache2\entries` | Opcional |
| `app.discord`, `app.claude` | Discord e Claude | Segura |
| `app.spotify` | Cache da interface; músicas offline ficam | Segura |
| `app.adobe.media` | Cache de mídia do Premiere e After Effects, criado há mais de 7 dias | Segura |
| `app.adobe.installers` | Sobras de instalação da Creative Cloud em `C:\adobeTemp`, com mais de 7 dias | Segura |
| `dev.vscode`, `dev.githubdesktop` | Visual Studio Code e GitHub Desktop | Segura |
| `dev.npm` | Pacotes baixados pelo npm há mais de 30 dias | Opcional |

## Pastas Temp

Até a `0.1.0-beta.2`, só saíam arquivos com mais de 3 dias, e pastas recentes ficavam mesmo vazias. Agora cada arquivo ou subpasta é tratado como um item:

- Sai inteiro, com subpastas, pastas vazias e arquivos somente leitura.
- Fica inteiro se qualquer arquivo dele estiver em uso ou tiver mudado na última hora. Assim um programa que roda a partir da Temp não perde metade dos arquivos.
- Em `Temp\Adobe` e `Temp\Low`, a unidade é cada item de dentro. Em `Temp\claude`, também, com prazo de 3 dias.
- Um item com repositório Git só sai após 7 dias parado.
- Links são removidos sem tocar no destino. Se `TEMP` apontar para uma pasta com outro nome, a regra não faz nada.

A lista de nomes preservados abaixo não vale para as pastas Temp, onde tudo é descartável.

## Proteções

- Com o aplicativo aberto, a regra é pulada. O T9Boost não fecha programas para limpar.
- Arquivos em uso são ignorados e contados no resultado.
- Nomes como `Cookies`, `Login Data`, `History`, `Bookmarks`, `Preferences`, `Extensions`, `IndexedDB`, `Local Storage`, `Session Storage`, `Service Worker`, `key4.db` e `logins.json` nunca são removidos, mesmo que apareçam dentro de uma pasta permitida.
- Links não são seguidos.
- A pasta `WinSxS` nunca é alterada diretamente.

## Fora do catálogo de propósito

- **Cache de shaders da Steam**: apagá-lo causa travamentos em jogos até a reconstrução.
- **`Program Files\NVIDIA Corporation\Installer2` e pastas da NVIDIA em `ProgramData`**: não há confirmação oficial de que sejam descartáveis, e a primeira é usada para desinstalar o driver.
- **Prefetch**: o Windows o usa para abrir programas mais rápido.
- **Registro**: remover entradas antigas não melhora o desempenho.

## Origem da regra `app.adobe.installers`

Um funcionário da Adobe confirma, no [fórum oficial](https://community.adobe.com/t5/creative-cloud-desktop-discussions/adobetemp-folder-in-c-drive/td-p/13338819), que a `adobeTemp` guarda temporários criados ao baixar atualizações e pode ser apagada. Há relato de que a Creative Cloud pede login uma vez depois disso; por isso a descrição avisa. Ela vem marcada a pedido do usuário.

## Ainda sem regra

ChatGPT, Steam, Epic Games, Battle.net, Photoshop e Illustrator. As regras entram depois de conferidas as pastas em instalações reais.
