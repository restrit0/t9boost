#!/usr/bin/env python3
"""Mostra, só com o que o GitHub informa, em que etapa está uma versão: compilação, testes, publicação e disponibilidade.

  acompanhar.py [commit]             situação agora
  acompanhar.py [commit] --esperar   espera até a versão ficar disponível, ou até a primeira reprovação; sem [publicar] no commit, até os testes acabarem

Sai com 0 quando deu certo, 1 quando reprovou ou o tempo acabou e 2 quando ainda está em andamento.
"""
import argparse
import json
import os
import re
import subprocess
import sys
import time
from datetime import datetime, timezone

REPO = "repos/restrit0/t9boost"
ARQUIVOS = {"T9Boost-Setup.exe", "t9boost-update.json", "t9boost-attestation.json"}
FALHAS = {"failure", "cancelled", "timed_out", "startup_failure", "action_required"}


def api(caminho):
    r = subprocess.run(["gh", "api", f"{REPO}/{caminho}"], capture_output=True, text=True)
    if r.returncode:
        raise ConnectionError(r.stderr.strip() or r.stdout.strip())
    return json.loads(r.stdout)


def git(*a):
    return subprocess.run(["git", *a], capture_output=True, text=True, check=True).stdout


def quando(texto):
    return datetime.fromisoformat(texto.replace("Z", "+00:00"))


def duracao(inicio, fim):
    s = max(0, int((fim - inicio).total_seconds()))
    return f"{s // 60} min {s % 60:02} s"


def acessivel(endereco):
    """Pede só o primeiro byte, sem baixar o arquivo."""
    return subprocess.run(["curl", "-fsSL", "--retry", "3", "-r", "0-0", "-o", os.devnull, endereco], capture_output=True).returncode == 0


def situacao(commit, versao, publicar):
    """(linhas, 0 pronto | 1 reprovado | 2 andando)"""
    agora = datetime.now(timezone.utc)
    execucoes = api(f"actions/runs?head_sha={commit}&per_page=30")["workflow_runs"]
    ci = min((e for e in execucoes if e["name"] == "CI"), key=lambda e: e["created_at"], default=None)
    if ci is None:
        return ["Testes ainda não começaram."], 2
    trabalhos = api(f"actions/runs/{ci['id']}/jobs?per_page=100")["jobs"]
    nome = lambda t: t["name"].split(" / ", 1)[-1]
    partes = {nome(t): t for t in trabalhos}
    inicio = quando(ci["created_at"])

    def marca(t):
        if t is None or t["status"] != "completed":
            return "…"
        return "✓" if t["conclusion"] == "success" else "–" if t["conclusion"] == "skipped" else "✗"

    modo = "a definir"
    if classificar := partes.get("Classificar a mudança"):
        if classificar["conclusion"] == "success":
            registro = subprocess.run(["gh", "api", f"{REPO}/actions/jobs/{classificar['id']}/logs"], capture_output=True, text=True).stdout
            modo = (re.findall(r'"modo": "([^"]+)"', registro) or [modo])[-1]
    compilar = partes.get("Compilar")
    testes = [t for n, t in partes.items() if n not in ("Classificar a mudança", "Compilar", "Aprovar") and t["conclusion"] != "skipped"]
    feitos = [t for t in testes if t["conclusion"] == "success"]
    ruins = [n for n, t in partes.items() if t["conclusion"] in FALHAS and n != "Aprovar"]
    linhas = [f"T9Boost {versao}", f"Modo: {modo}", f"{marca(compilar)} Compilação"]
    situacao_testes = "✗" if ruins else "✓" if ci["conclusion"] == "success" else "…"
    linhas.append(f"{situacao_testes} Testes: {len(feitos)} de {len(testes)} partes aprovadas" + (f"; reprovadas: {', '.join(ruins)}" if ruins else ""))
    andando = [f"{nome(t)} ({duracao(quando(t['started_at']), agora)})" for t in trabalhos if t["status"] == "in_progress"]
    if andando:
        linhas.append("  agora: " + ", ".join(andando))
    if ruins or ci["conclusion"] in FALHAS:
        return linhas + [f"Tempo: {duracao(inicio, quando(ci['updated_at']) if ci['status'] == 'completed' else agora)}", ci["html_url"]], 1
    if ci["conclusion"] != "success":
        return linhas + [f"Tempo decorrido: {duracao(inicio, agora)}"], 2
    if not publicar:
        return linhas + [f"Tempo: {duracao(inicio, quando(ci['updated_at']))}"], 0

    for e in api("actions/runs?per_page=30")["workflow_runs"]:
        if e["head_sha"] == commit or e["head_branch"] == f"v{versao}":
            if e["name"] in ("Versionar", "Publicar versão") and e["conclusion"] in FALHAS and quando(e["created_at"]) > inicio:
                return linhas + [f"✗ Publicação: {e['name']}", e["html_url"]], 1
    publicada = next((r for r in api("releases?per_page=30") if r["tag_name"] == f"v{versao}" and not r["draft"]), None)
    conferida = any(e["name"] == "Publicar versão" and e["head_branch"] == f"v{versao}" and e["conclusion"] == "success" for e in api("actions/workflows/release.yml/runs?per_page=10")["workflow_runs"])
    if publicada is None or not conferida:
        return linhas + ["… Publicação", f"Tempo decorrido: {duracao(inicio, agora)}"], 2
    if {a["name"] for a in publicada["assets"]} != ARQUIVOS or not all(acessivel(a["browser_download_url"]) for a in publicada["assets"]):
        return linhas + ["✗ Publicação: faltam arquivos ou eles não abrem", publicada["html_url"]], 1
    return linhas + ["✓ Publicação concluída", "✓ Atualização disponível", f"Tempo total: {duracao(inicio, quando(publicada['published_at']))}", publicada["html_url"]], 0


def principal():
    p = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    p.add_argument("commit", nargs="?", default="HEAD")
    p.add_argument("--esperar", action="store_true")
    p.add_argument("--minutos", type=int, default=60)
    a = p.parse_args()
    commit = git("rev-parse", a.commit).strip()
    versao = re.search(r"<Version>([^<]+)</Version>", git("show", f"{commit}:Directory.Build.props")).group(1)
    publicar = "[publicar]" in git("log", "-1", "--format=%B", commit) or git("branch", "-r", "--contains", commit).find("origin/main") >= 0
    # Um commit que já está na main foi enviado à publicação, com ou sem a marca.
    limite, linhas, codigo = time.monotonic() + a.minutos * 60, [], 2
    while True:
        try:
            linhas, codigo = situacao(commit, versao, publicar)
        except (OSError, json.JSONDecodeError) as e:
            linhas = linhas or [f"O GitHub não respondeu: {e}"]
        if codigo != 2 or not a.esperar or time.monotonic() > limite:
            break
        time.sleep(15)
    print("\n".join(linhas))
    return 1 if codigo == 2 and a.esperar else codigo


if __name__ == "__main__":
    sys.exit(principal())
