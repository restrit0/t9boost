# Regras de limpeza

A limpeza só alcança as pastas desta lista, definida em `src/T9Boost.Core/Cleaning/CleaningCatalog.cs`. Não existe varredura genérica.

"Segura" significa marcada por padrão. "Opcional" significa desmarcada, porque tem algum efeito perceptível.

## Windows

| Regra | O que remove | Idade mínima | Tipo |
| --- | --- | --- | --- |
| `user.temp` | `%TEMP%` | 3 dias | Segura |
| `windows.temp` | `Windows\Temp` | 3 dias | Segura, administrador |
| `user.reports` | `%LocalAppData%\CrashDumps` e relatórios WER do usuário | 7 dias | Segura |
| `windows.reports` | Relatórios WER em `ProgramData` | 7 dias | Segura, administrador |
| `windows.dumps` | `MEMORY.DMP`, `Minidump` e `LiveKernelReports` | 30 dias | Opcional, administrador |
| `windows.components` | Componentes substituídos, pelo DISM oficial | Definida pelo Windows | Opcional, administrador |
| `user.webcache` | `INetCache` | 7 dias | Segura |
| `user.thumbnails` | `thumbcache_*.db` | Nenhuma | Opcional |
| `bin.empty` | Lixeira, pela API do Windows | Nenhuma | Opcional, irreversível |

## Aplicativos

Em navegadores e aplicativos baseados em Chromium, somente `Cache\Cache_Data`, `Code Cache` e `GPUCache`.

| Regra | Aplicativo | Tipo |
| --- | --- | --- |
| `app.chrome`, `app.edge`, `app.brave` | Google Chrome, Microsoft Edge e Brave, em cada perfil | Segura |
| `app.firefox` | Firefox, somente `cache2\entries` | Segura |
| `app.discord`, `app.claude` | Discord e Claude | Segura |
| `app.spotify` | Cache da interface; músicas offline ficam | Segura |
| `app.adobe.media` | Cache de mídia do Premiere e After Effects, criado há mais de 30 dias | Opcional |
| `app.adobe.installers` | Sobras de instalação da Creative Cloud em `C:\adobeTemp`, com mais de 7 dias | Opcional |
| `dev.vscode`, `dev.githubdesktop` | Visual Studio Code e GitHub Desktop | Segura |
| `dev.npm` | Pacotes baixados pelo npm há mais de 30 dias | Opcional |

## Proteções

- Com o aplicativo aberto, a regra é pulada. O T9Boost não fecha programas para limpar.
- Arquivos em uso são ignorados e contados no resultado.
- Nomes como `Cookies`, `Login Data`, `History`, `Bookmarks`, `Preferences`, `Extensions`, `IndexedDB`, `Local Storage`, `Session Storage`, `Service Worker`, `key4.db` e `logins.json` nunca são removidos, mesmo que apareçam dentro de uma pasta permitida.
- Links não são seguidos.
- A pasta `WinSxS` nunca é alterada diretamente.

## Fora do catálogo de propósito

- **Caches de shaders** (DirectX, NVIDIA, AMD e Steam): apagá-los causa travamentos em jogos até a reconstrução.
- **Prefetch**: o Windows o usa para abrir programas mais rápido.
- **Registro**: remover entradas antigas não melhora o desempenho.

## Origem da regra `app.adobe.installers`

Um funcionário da Adobe confirma, no [fórum oficial](https://community.adobe.com/t5/creative-cloud-desktop-discussions/adobetemp-folder-in-c-drive/td-p/13338819), que a `adobeTemp` guarda temporários criados ao baixar atualizações e pode ser apagada. Há relato de que a Creative Cloud pede login uma vez depois disso; por isso a regra é opcional.

## Ainda sem regra

ChatGPT, Steam, Epic Games, Battle.net, Photoshop e Illustrator. As regras entram depois de conferidas as pastas em instalações reais.
