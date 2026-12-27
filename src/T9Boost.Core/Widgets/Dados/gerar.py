"""Gera cidades.gz, a lista que diz o nome da cidade sem consultar a internet. Uma linha por cidade: país;estado;nome;latitude;longitude;mil habitantes.

Municípios do Brasil: pacote npm municipios-brasil 0.2.1 (MIT, base IBGE). Resto do mundo e habitantes: pacote PyPI geonamescache 3.0.2 (MIT), com
dados do GeoNames (CC BY 4.0), só cidades com mais de 15 mil habitantes.

    python3 -I gerar.py <pasta do geonamescache>/data <pasta do municipios-brasil>/dist/chunks/municipios-*.mjs
"""
import gzip
import json
import pathlib
import re
import sys

UF = dict(item.split(':') for item in 'AC:Acre,AL:Alagoas,AP:Amapá,AM:Amazonas,BA:Bahia,CE:Ceará,DF:Distrito Federal,ES:Espírito Santo,GO:Goiás,MA:Maranhão,MT:Mato Grosso,MS:Mato Grosso do Sul,MG:Minas Gerais,PA:Pará,PB:Paraíba,PR:Paraná,PE:Pernambuco,PI:Piauí,RJ:Rio de Janeiro,RN:Rio Grande do Norte,RS:Rio Grande do Sul,RO:Rondônia,RR:Roraima,SC:Santa Catarina,SP:São Paulo,SE:Sergipe,TO:Tocantins'.split(','))
dados, municipios = pathlib.Path(sys.argv[1]), pathlib.Path(sys.argv[2]).read_text(encoding='utf-8')
brasil = json.loads(re.search(r'JSON\.parse\(\s*`(\[.*?\])`', municipios, re.S).group(1))
mundo = json.loads((dados / 'cities500.json').read_text(encoding='utf-8')).values()

# O maior lugar com o mesmo nome a menos de uns 30 km é a sede do município.
habitantes = {}
for c in mundo:
    if c['countrycode'] == 'BR':
        habitantes.setdefault(c['name'].casefold(), []).append(c)


def moradores(m):
    perto = [c['population'] for c in habitantes.get(m['nome'].casefold(), []) if abs(c['latitude'] - m['latitude']) < 0.3 and abs(c['longitude'] - m['longitude']) < 0.3]
    return max(perto, default=0) // 1000


linhas = [('BR', UF[m['uf']], m['nome'], f"{m['latitude']:.2f}", f"{m['longitude']:.2f}", str(moradores(m))) for m in brasil]
linhas += [(c['countrycode'], '', c['name'], f"{c['latitude']:.2f}", f"{c['longitude']:.2f}", str(c['population'] // 1000))
           for c in json.loads((dados / 'cities15000.json').read_text(encoding='utf-8')).values() if c['countrycode'] != 'BR']
assert len(brasil) > 5500 and not any(';' in campo or '\n' in campo for linha in linhas for campo in linha)
texto = '\n'.join(';'.join(linha) for linha in sorted(linhas))
(pathlib.Path(__file__).parent / 'cidades.gz').write_bytes(gzip.compress(texto.encode(), 9, mtime=0))
print(len(brasil), 'municípios e', len(linhas) - len(brasil), 'cidades de outros países')
