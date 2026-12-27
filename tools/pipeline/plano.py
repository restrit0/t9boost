#!/usr/bin/env python3
"""Decide sozinho quanto uma versão precisa ser testada antes de chegar ao usuário.

Compara o commit com a última versão publicada, e não com o commit anterior: nada que ainda não foi publicado fica sem teste. Cada arquivo
recebe um risco pelas regras de regras.json; na dúvida, o mais alto. Quem usa o que mudou entra no plano, e um componente crítico entre eles
eleva o nível. Regras e motivos em docs/PUBLICACAO.md.
"""
import argparse
import fnmatch
import json
import os
import re
import subprocess
import sys
import xml.etree.ElementTree as xml
from collections import Counter
from pathlib import Path

PASTA = Path(__file__).resolve().parent
NIVEIS = ["rapido", "intermediario", "critico"]
NOMES = {"rapido": "Fast Build", "intermediario": "Smart Build", "critico": "Safe Build"}
MAQUINAS = ["windows-2025", "windows-11-arm"]


# ---------- O que mudou dentro de um arquivo ----------

def separar(codigo):
    """Divide código C# em (código sem comentários nem textos, lista de textos). Um texto com valores no meio, {x}, conserva os valores no código."""
    saida, textos, i, n = [], [], 0, len(codigo)
    while i < n:
        if codigo.startswith("//", i):
            i = codigo.find("\n", i)
            i = n if i < 0 else i
            continue
        if codigo.startswith("/*", i):
            fim = codigo.find("*/", i + 2)
            i = n if fim < 0 else fim + 2
            saida.append(" ")
            continue
        if codigo[i] == "'":
            m = re.compile(r"'(\\.[^']*|[^'\\])'").match(codigo, i)
            if m:
                saida.append(m.group())
                i = m.end()
                continue
        m = re.compile(r'[$@]*"').match(codigo, i)
        if not m:
            saida.append(codigo[i])
            i += 1
            continue
        prefixo, i = m.group()[:-1], m.end() - 1
        if codigo.startswith('"""', i):
            aspas = re.compile(r'"+').match(codigo, i).group()
            fim = codigo.find(aspas, i + len(aspas))
            fim = n if fim < 0 else fim + len(aspas)
            saida.append(prefixo + codigo[i:fim])  # Blocos longos costumam ser dados: contam como código.
            i = fim
            continue
        i += 1
        texto, valores = [], []
        while i < n and codigo[i] != '"' or ("@" in prefixo and codigo.startswith('""', i)):
            c = codigo[i]
            if "@" in prefixo and codigo.startswith('""', i):
                texto.append('""')
                i += 2
            elif c == "\\" and "@" not in prefixo:
                texto.append(codigo[i:i + 2])
                i += 2
            elif c == "{" and "$" in prefixo and not codigo.startswith("{{", i):
                fundo, inicio = 0, i
                while i < n:
                    if codigo[i] == '"':  # Texto dentro do valor.
                        i = codigo.find('"', i + 1)
                        if i < 0:
                            return codigo, []
                    fundo += (codigo[i] == "{") - (codigo[i] == "}")
                    i += 1
                    if fundo == 0:
                        break
                valores.append(codigo[inicio:i])
                texto.append("{}")
            elif codigo.startswith(("{{", "}}"), i) and "$" in prefixo:
                texto.append(codigo[i:i + 2])
                i += 2
            else:
                texto.append(c)
                i += 1
        i += 1
        textos.append("".join(texto))
        saida.append(f'{prefixo}"{len(valores)}{"".join(valores)}"')
    return re.sub(r"\s+", " ", "".join(saida)).strip(), textos


def e_frase(texto):
    """Uma frase para o usuário, e não um endereço, uma chave ou um comando."""
    return " " in texto.strip() and bool(re.search(r"[a-zà-ú]{2}", texto)) and not re.search(r"[\\/=<>|%]|\.\w{2,4}\b|HK[A-Z_]{2,}", texto)


def so_texto(antes, depois):
    codigo_a, textos_a = separar(antes)
    codigo_b, textos_b = separar(depois)
    return codigo_a == codigo_b and len(textos_a) == len(textos_b) and all(a == b or e_frase(a) and e_frase(b) for a, b in zip(textos_a, textos_b))


APARENCIA = {
    "Text", "Content", "Header", "ToolTip", "Margin", "Padding", "Width", "Height", "MinWidth", "MinHeight", "MaxWidth", "MaxHeight", "FontSize", "FontWeight",
    "FontFamily", "FontStyle", "LineHeight", "Foreground", "Background", "BorderBrush", "BorderThickness", "CornerRadius", "Fill", "Stroke", "StrokeThickness",
    "HorizontalAlignment", "VerticalAlignment", "HorizontalContentAlignment", "VerticalContentAlignment", "TextAlignment", "TextWrapping", "TextTrimming",
    "Orientation", "Grid.Row", "Grid.Column", "Grid.RowSpan", "Grid.ColumnSpan", "DockPanel.Dock", "Columns", "Rows", "Stretch", "Data", "Source", "Color",
    "Offset", "AutomationProperties.Name", "Style", "Opacity",
}
ENFEITES = {"Border", "Grid", "StackPanel", "DockPanel", "WrapPanel", "UniformGrid", "TextBlock", "Run", "LineBreak", "Path", "Rectangle", "Ellipse", "Image", "Viewbox", "Separator", "ColumnDefinition", "RowDefinition", "Grid.ColumnDefinitions", "Grid.RowDefinitions"}


def partes_funcionais(codigo):
    """O que um arquivo de tela faz, sem a aparência: elementos com ligação, comando, nome, estilo próprio ou comportamento."""
    contagem = Counter()

    def ver(elemento, caminho):
        nome = elemento.tag.rsplit("}", 1)[-1]
        resto = []
        for chave, valor in elemento.attrib.items():
            chave = chave.rsplit("}", 1)[-1] if chave.startswith("{") else chave
            recurso = valor.startswith(("{StaticResource", "{DynamicResource"))
            if nome == "Setter" and chave == "Value" and elemento.attrib.get("Property") in APARENCIA and (recurso or not valor.startswith("{")):
                continue
            if chave not in APARENCIA or valor.startswith("{") and not recurso:
                resto.append((chave, valor))
        if resto or nome not in ENFEITES:
            contagem[(nome, tuple(sorted(resto)), caminho if nome == "Setter" else "")] += 1
        dono = nome + str(sorted(resto))
        for filho in elemento:
            ver(filho, dono)

    ver(xml.fromstring(codigo), "")
    return contagem


def so_aparencia(caminho, antes, depois):
    if antes is None or depois is None:
        return False
    try:
        if caminho.endswith(".xaml"):
            return partes_funcionais(antes) == partes_funcionais(depois)
        return caminho.endswith(".cs") and caminho.startswith("src/T9Boost.App/") and so_texto(antes, depois)
    except xml.ParseError:
        return False


# ---------- Regras ----------

def combina(caminho, padroes):
    return any(fnmatch.fnmatchcase(caminho, p) or p.startswith("**/") and fnmatch.fnmatchcase(caminho, p[3:]) for p in padroes)


class Regras:
    def __init__(self, dados):
        self.grupos, self.juntas, self.centrais, self.regras = dados["areas"], dados["juntas"], dados["centrais"], dados["regras"]
        self.todas = [a for grupo in self.grupos.values() for a in grupo]

    def de(self, caminho):
        return next((r for r in self.regras if combina(caminho, r["arquivos"])), {"nivel": "critico"})

    def areas(self, regra):
        return {a for nome in regra.get("areas", []) for a in self.grupos.get(nome, [nome])}

    def maquinas(self, areas):
        """Uma entrada por máquina, com as partes curtas que a dividem separadas por vírgula."""
        divisao = {}
        for area in areas:
            grupo = next((tuple(j) for j in self.juntas if area in j), (area,))
            divisao.setdefault(grupo, []).append(area)
        return [",".join(partes) for partes in divisao.values()]

    def critico(self, caminho):
        """Um componente crítico em si. Uma tela que só mostra o que ele faz não é: quando usa o que mudou, ela é testada, sem subir o nível."""
        return self.de(caminho)["nivel"] == "critico"


def so_versao(antes, depois):
    limpo = [re.sub(r"<Version>[^<]*</Version>", "", t or "") for t in (antes, depois)]
    return antes is not None and depois is not None and limpo[0] == limpo[1]


# ---------- Quem usa o que mudou ----------

# Só os tipos do próprio arquivo, sem recuo: os internos a outro tipo têm nomes comuns, como Area ou Item, e não são usados de fora.
DECLARACAO = re.compile(r"^(?:(?:public|internal|file|static|sealed|abstract|partial|readonly|ref|unsafe)\s+)*(?:class|struct|interface|enum|record(?:\s+(?:class|struct))?)\s+([A-Z]\w+)", re.M)


class Dependencias:
    """Quem usa os tipos declarados em cada arquivo, pelos nomes. Um nome igual em outro lugar só inclui testes a mais, nunca a menos."""

    def __init__(self, fontes, regras):
        self.regras, self.palavras, self.tipos = regras, {}, {}
        for caminho, codigo in fontes.items():
            limpo = separar(codigo)[0] if caminho.endswith(".cs") else codigo
            self.palavras[caminho] = set(re.findall(r"[A-Z]\w+", limpo))
            for tipo in DECLARACAO.findall(codigo) if caminho.endswith(".cs") else []:
                self.tipos.setdefault(tipo, set()).add(caminho)

    def de(self, caminho):
        """Todos os arquivos que dependem deste, direta ou indiretamente. Os centrais, que juntam o aplicativo inteiro, encerram o caminho."""
        vistos, fila = {caminho}, [caminho]
        while fila:
            atual = fila.pop()
            if combina(atual, self.regras.centrais):
                continue
            tipos = {t for t, donos in self.tipos.items() if atual in donos}
            for outro, palavras in self.palavras.items():
                if outro not in vistos and palavras & tipos:
                    vistos.add(outro)
                    fila.append(outro)
        return vistos - {caminho}


# ---------- O plano ----------

def planejar(mudancas, regras, dependencias, minimo="rapido", motivos_minimo=()):
    """mudancas: [(caminho, antes ou None, depois ou None)]."""
    nivel, areas, motivos = NIVEIS.index(minimo), set(), list(motivos_minimo)

    def subir(novo, motivo):
        nonlocal nivel
        if NIVEIS.index(novo) > nivel:
            nivel = NIVEIS.index(novo)
        if novo != "rapido":
            motivos.append(f"{NOMES[novo]}: {motivo}")

    for caminho, antes, depois in sorted(mudancas, key=lambda m: m[0]):
        if caminho == "Directory.Build.props" and so_versao(antes, depois):
            continue
        regra = regras.de(caminho)
        areas |= regras.areas(regra)
        if regra["nivel"] == "rapido":
            continue
        if regra["nivel"] == "visual" and so_aparencia(caminho, antes, depois):
            continue
        risco = regra.get("senao", "intermediario") if regra["nivel"] == "visual" else regra["nivel"]
        subir(risco, caminho)
        if risco == "critico" or not caminho.endswith(".cs") or not caminho.startswith("src/"):
            continue
        for outro in sorted(dependencias.de(caminho)):
            if combina(outro, regras.centrais):
                areas.add("paginas")
                continue
            areas |= regras.areas(regras.de(outro))
            if regras.critico(outro):
                subir("critico", f"{outro} usa {caminho}")
                break

    escolhido = NIVEIS[nivel]
    if escolhido == "critico":
        areas = set(regras.todas)
    areas.add("paginas")  # Abrir, percorrer todas as páginas e medir o consumo nunca fica de fora.
    interface = regras.maquinas(a for a in regras.grupos["interface"] if a in areas)
    windows = regras.maquinas(a for a in regras.grupos["windows"] if a in areas)
    return {
        "nivel": escolhido, "modo": NOMES[escolhido], "interface": interface,
        "glass": [{"maquina": m, "etapa": e} for e in windows for m in MAQUINAS],
        "motivos": list(dict.fromkeys(motivos)),
    }


# ---------- Repositório ----------

def git(*argumentos, vazio=False):
    r = subprocess.run(["git", *argumentos], capture_output=True)
    if r.returncode:
        if vazio:
            return None
        raise SystemExit(f"git {' '.join(argumentos)}: {r.stderr.decode(errors='replace')}")
    return r.stdout.decode("utf-8", errors="replace").replace("\r\n", "\n").lstrip("\ufeff")


def ultima_publicada(commit, publicadas):
    """A versão publicada mais próxima deste commit, entre as que fazem parte da história dele."""
    anteriores = [t for t in publicadas if subprocess.run(["git", "merge-base", "--is-ancestor", f"refs/tags/{t}", commit], capture_output=True).returncode == 0]
    return min(anteriores, key=lambda t: int(git("rev-list", "--count", f"{t}..{commit}")), default=None)


def do_repositorio(base, commit, regras, **opcoes):
    mudancas = []
    for linha in git("-c", "core.quotepath=off", "diff", "--no-renames", "--name-status", base, commit).splitlines():
        estado, caminho = linha.split("\t", 1)
        mudancas.append((caminho, None if estado == "A" else git("show", f"{base}:{caminho}"), None if estado == "D" else git("show", f"{commit}:{caminho}")))
    fontes = {c: git("show", f"{commit}:{c}") for c in git("ls-tree", "-r", "--name-only", commit, "src").splitlines() if c.endswith((".cs", ".xaml"))}
    # O que foi apagado ainda conta: quem usava também muda.
    fontes |= {c: antes for c, antes, depois in mudancas if depois is None and c.startswith("src/") and c.endswith(".cs")}
    return planejar(mudancas, regras, Dependencias(fontes, regras), **opcoes)


def principal():
    p = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    p.add_argument("commit", nargs="?", default="HEAD")
    p.add_argument("--base", help="Compara com esta versão, em vez da última publicada.")
    p.add_argument("--publicadas", help="Arquivo com as tags publicadas, uma por linha.")
    p.add_argument("--completo", metavar="MOTIVO", default="", help="Exige a bateria completa.")
    a = p.parse_args()
    regras = Regras(json.loads((PASTA / "regras.json").read_text(encoding="utf-8")))
    base = a.base or ultima_publicada(a.commit, Path(a.publicadas).read_text().split() if a.publicadas else [])
    exigido = a.completo or ("" if base else "nenhuma versão publicada para comparar")
    opcoes = {"minimo": "critico", "motivos_minimo": [f"{NOMES['critico']}: {exigido}"]} if exigido else {}
    plano = do_repositorio(base, a.commit, regras, **opcoes) if base else planejar([], regras, Dependencias({}, regras), **opcoes)
    plano["base"] = base or ""
    print(json.dumps(plano, ensure_ascii=False, indent=2))
    if saida := os.environ.get("GITHUB_OUTPUT"):
        with open(saida, "a", encoding="utf-8") as f:
            for chave in ("nivel", "modo", "base"):
                f.write(f"{chave}={plano[chave]}\n")
            for chave in ("interface", "glass"):
                f.write(f"{chave}={json.dumps(plano[chave])}\n")
    if resumo := os.environ.get("GITHUB_STEP_SUMMARY"):
        partes = ",".join(plano["interface"] + list(dict.fromkeys(g["etapa"] for g in plano["glass"]))).split(",")
        with open(resumo, "a", encoding="utf-8") as f:
            f.write(f"### Modo: {plano['modo']}\n\nComparado com {base or 'nada'}. Partes testadas: {', '.join(partes)}.\n\n" + "".join(f"- {m}\n" for m in plano["motivos"][:20]) + "\n")
    return 0


if __name__ == "__main__":
    sys.exit(principal())
