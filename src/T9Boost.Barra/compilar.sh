#!/bin/bash
# Compila barra.cpp para os dois processadores, em src/T9Boost.Windows/Glass/Modulos. Precisa de Linux x64, curl, unzip, 7z e python3.
# Todas as ferramentas têm versão e hash fixos, e o resultado é sempre o mesmo, byte a byte: rodar de novo prova que os arquivos do
# repositório saíram deste código. Depois de mudar barra.cpp, atualize os hashes em GlassCatalog.TaskbarZoom.
#   compilar.sh [pasta de trabalho]     as ferramentas ficam nela e são reaproveitadas
set -euo pipefail
aqui=$(cd "$(dirname "$0")" && pwd)
saida=$aqui/../T9Boost.Windows/Glass/Modulos
pasta=${1:-$(mktemp -d)}
mkdir -p "$pasta" "$saida"
cd "$pasta"

baixar() { # nome, hash, endereço
  [ -f "$1" ] || curl -fsSL -o "$1" "$3"
  echo "$2  $1" | sha256sum -c --quiet
}
# Compilador, cabeçalhos do Windows (C++/WinRT) e a interface dos módulos do Windhawk.
baixar zig.whl ea6cc5d87b033cf0aedfbc8f9549a908cae6c50ac31f1698188fa48a74524b54 "$(curl -fsSL https://pypi.org/pypi/ziglang/0.17.1/json | python3 -c 'import json,sys; print(next(u["url"] for u in json.load(sys.stdin)["urls"] if "manylinux_2_12_x86_64" in u["filename"]))')"
baixar sdk.nupkg 39173d78ec05c7c123928fd45f5f3b84d2933c1a87cec015c90227b30bc950bd https://api.nuget.org/v3-flatcontainer/microsoft.windows.sdk.cpp/10.0.26100.4654/microsoft.windows.sdk.cpp.10.0.26100.4654.nupkg
baixar windhawk.exe 5116cc1703384aac88b8d7a3b57f172aea5da32b6df7355fb2f8247d23813c8f https://github.com/ramensoftware/windhawk/releases/download/v1.7.3/windhawk_setup.exe
[ -d zig ] || { unzip -q zig.whl -d zig.parte; mv zig.parte zig; }
[ -d windhawk ] || { 7z x -y -owindhawk.parte windhawk.exe >/dev/null; mv windhawk.parte windhawk; }
if [ ! -d sdk ]; then
  unzip -q sdk.nupkg 'c/Include/*/cppwinrt/*' -d sdk.parte
  # O pacote traz os nomes em minúsculas, e os cabeçalhos se incluem com maiúsculas: no Linux são arquivos diferentes.
  python3 - "$aqui/barra.cpp" <<'P'
import glob, os, re, sys
raiz = glob.glob('sdk.parte/c/Include/*/cppwinrt/winrt')[0]
nomes = set(re.findall(r'<winrt/([\w.]+\.h)>', open(sys.argv[1], encoding='utf-8').read()))
for pasta, _, arquivos in os.walk(raiz):
    for arquivo in arquivos:
        texto = open(os.path.join(pasta, arquivo), encoding='utf-8-sig', errors='ignore').read()
        nomes |= set(re.findall(r'#include\s+[<"](?:winrt/)?((?:impl/)?[\w.]+\.h)[">]', texto))
for nome in nomes:
    pedido, real = os.path.join(raiz, nome), os.path.join(raiz, nome.lower())
    if not os.path.lexists(pedido) and os.path.exists(real): os.symlink(os.path.basename(real), pedido)
P
  mv sdk.parte sdk
fi

# As funções do Windows Runtime ficam todas em combase.dll.
printf 'LIBRARY combase.dll\nEXPORTS\n' > combase.def
printf '%s\n' RoGetActivationFactory RoOriginateLanguageException RoOriginateError RoTransformError RoGetAgileReference RoFailFastWithErrorContext \
  RoCaptureErrorContext RoReportUnhandledError SetRestrictedErrorInfo GetRestrictedErrorInfo WindowsCreateString WindowsCreateStringReference WindowsDeleteString \
  WindowsDuplicateString WindowsGetStringRawBuffer WindowsGetStringLen WindowsPreallocateStringBuffer WindowsPromoteStringBuffer WindowsDeleteStringBuffer >> combase.def
export ZIG_GLOBAL_CACHE_DIR=$pasta/cache ZIG_LOCAL_CACHE_DIR=$pasta/cache
zig=$pasta/zig/ziglang/zig
chmod +x "$zig"
cp "$aqui/barra.cpp" barra.cpp # Nome relativo: a pasta de quem compila não entra no arquivo.

compilar() { # processador do zig, nome do Windhawk, máquina
  mkdir -p "lib/$2" "feito/$2"
  "$zig" dlltool -d combase.def -l "lib/$2/libcombaserun.a" -m "$3"
  "$zig" c++ -target "$1-windows-gnu" -std=c++23 -O2 -shared -s -DUNICODE -D_UNICODE -DWINVER=0x0A00 -D_WIN32_IE=0x0A00 -DNTDDI_VERSION=0x0A000008 -D__USE_MINGW_ANSI_STDIO=0 -DWH_MOD \
    '-DWH_MOD_ID=L"taskbar-icon-pop-up-animation"' '-DWH_MOD_VERSION=L"1.1.0"' -include windhawk_api.h -I windhawk/Compiler/include -isystem "$(echo sdk/c/Include/*/cppwinrt)" \
    -Wall -Wno-unused-function -Wno-pragma-pack -Wno-pragma-system-header-outside-header -x c++ barra.cpp -x none "windhawk/Engine/\$R1/$2/windhawk.lib" \
    "-Llib/$2" -lcombaserun -ldwmapi -lole32 -loleaut32 -luser32 -lversion -lshell32 -luuid -lgdi32 -o "feito/$2/barra.dll"
  cp "feito/$2/barra.dll" "$saida/barra-$2.dll"
}
compilar x86_64 64 i386:x86-64 &
compilar aarch64 arm64 arm64 &
wait -n; wait -n
sha256sum "$saida"/barra-*.dll
