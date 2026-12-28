# Avisos de terceiros

O T9Boost distribui, sem modificações, os componentes abaixo.

| Componente | Licença | Código-fonte |
| --- | --- | --- |
| .NET e Windows Presentation Foundation | MIT | https://github.com/dotnet/dotnet |
| CommunityToolkit.Mvvm | MIT | https://github.com/CommunityToolkit/dotnet |
| Microsoft.Data.Sqlite | MIT | https://github.com/dotnet/efcore |
| SQLitePCLRaw | Apache 2.0 | https://github.com/ericsink/SQLitePCL.raw |
| SQLite | Domínio público | https://sqlite.org |
| LibreHardwareMonitorLib e dependências | MPL 2.0 | https://github.com/LibreHardwareMonitor/LibreHardwareMonitor |
| PresentMon 2.3.1 (Intel Corporation) | MIT | https://github.com/GameTechDev/PresentMon |
| SharpVectors 1.8.6 (Elinam LLC) | BSD de 3 cláusulas | https://github.com/ElinamLLC/SharpVectors |
| SkiaSharp 4.159.0 (Xamarin e Microsoft) | MIT; componentes em `AVISOS-SKIASHARP.txt` | https://github.com/mono/SkiaSharp |
| Raiz de confiança do Sigstore | Apache 2.0 | https://github.com/sigstore/root-signing |

## Baixados somente se você ativar o Windows Glass

O T9Boost não distribui estes programas. Ele os baixa sem modificações, do endereço oficial, para o seu computador.

| Componente | Autor | Licença | Código-fonte |
| --- | --- | --- | --- |
| Windhawk 1.7.3 | Michael Maltsev (ramensoftware) | GPL 3.0 | https://github.com/ramensoftware/windhawk |
| Windows 11 File Explorer Styler, Taskbar Styler, Start Menu Styler, Notification Center Styler, Taskbar height and icon size e Resource Redirect | Michael Maltsev (m417z) | GPL 3.0 | https://github.com/ramensoftware/windhawk-mods |
| Explorer Translucent Menus | alkali210 | GPL 3.0 ou posterior | https://github.com/ramensoftware/windhawk-mods |

## Dentro do aplicativo, para o Windows Glass

O módulo do zoom da barra (`src/T9Boost.Barra`) é uma versão modificada pelo T9Boost do Taskbar Icon Pop-Up Animation 1.1.0, de VibeHurt, derivado de Taskbar Dock Animation (Ph0en1x-dev) e Taskbar Dock Animation Plus (incconutwo). A licença é a MIT, a padrão do repositório https://github.com/ramensoftware/windhawk-mods. O arquivo compilado também contém partes do C++/WinRT (Microsoft, MIT), da libc++ (LLVM, Apache 2.0 com exceção LLVM) e do mingw-w64 (ZPL 2.1 e domínio público).

## Nomes e lugares das cidades

`cidades.gz` reúne os municípios do Brasil do pacote [municipios-brasil](https://github.com/gusnips/municipios-brasil) (Gustavo Salomé, MIT, base IBGE) e as cidades do [GeoNames](https://www.geonames.org/) ([CC BY 4.0](https://creativecommons.org/licenses/by/4.0/)), pelo pacote [geonamescache](https://github.com/yaph/geonamescache) (Ramiro Gómez, MIT). Os dados foram reduzidos a país, estado, nome, coordenadas arredondadas e tamanho aproximado.

## Licença MIT

```
Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated documentation files (the "Software"), to deal in the Software without restriction, including without limitation the rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
```

## Geração do instalador

O instalador é gerado com o Inno Setup (https://jrsoftware.org/isinfo.php).

Os componentes sob a MPL 2.0 permanecem sob essa licença, e o código-fonte deles está disponível nos endereços acima.

## PresentMon

```
Copyright (C) 2017-2024 Intel Corporation

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"),
to deal in the Software without restriction, including without limitation
the rights to use, copy, modify, merge, publish, distribute, sublicense,
and/or sell copies of the Software, and to permit persons to whom
the Software is furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included
in all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS
OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT.  IN NO EVENT SHALL
THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES
OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE,
ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE
OR OTHER DEALINGS IN THE SOFTWARE.
```

## SharpVectors

```
BSD 3-Clause License

Copyright (c) 2010 - 2026, Elinam LLC
All rights reserved.

Redistribution and use in source and binary forms, with or without
modification, are permitted provided that the following conditions are met:

* Redistributions of source code must retain the above copyright notice, this
  list of conditions and the following disclaimer.

* Redistributions in binary form must reproduce the above copyright notice,
  this list of conditions and the following disclaimer in the documentation
  and/or other materials provided with the distribution.

* Neither the name of the copyright holder nor the names of its
  contributors may be used to endorse or promote products derived from
  this software without specific prior written permission.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS "AS IS"
AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE
IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE ARE
DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT HOLDER OR CONTRIBUTORS BE LIABLE
FOR ANY DIRECT, INDIRECT, INCIDENTAL, SPECIAL, EXEMPLARY, OR CONSEQUENTIAL
DAMAGES (INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR
SERVICES; LOSS OF USE, DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER
CAUSED AND ON ANY THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY,
OR TORT (INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE
OF THIS SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.


-------------------------------------------------------------------------------------------------------------------
Brotli License (https://github.com/google/brotli)
Copyright (c) 2009, 2010, 2013-2016 by the Brotli Authors.

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in
all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT.  IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
THE SOFTWARE.

-------------------------------------------------------------------------------------------------------------------
MinIoC License (https://github.com/microsoft/MinIoC)
MIT License

Copyright (c) Microsoft Corporation. All rights reserved.

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE
```

## PawnIO

Driver de leitura do hardware, de namazso, sob a GPL-2.0 com exceção para programas que se comunicam com ele pela interface de dispositivo. O T9Boost não o distribui: baixa o instalador oficial, sem alterações, somente quando o usuário pede a temperatura do processador. Código em https://github.com/namazso/PawnIO.

## Consultado somente se você escolher uma cidade

A previsão do tempo é do [Open-Meteo.com](https://open-meteo.com/), sob a licença [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/). Os valores são arredondados e o código do tempo é descrito em português.
