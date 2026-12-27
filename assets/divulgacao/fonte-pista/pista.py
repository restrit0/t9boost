# Filme "A pista": o ícone do T9Boost percorre as palavras, em 3D. Uso: python pista.py <quadros> <pasta> [amostras] [escala]
#   <quadros>: "0-150" (intervalo, sem o último) ou "12,40,77"
import sys, os, math, random, time
import bpy, numpy as np
import uharfbuzz as hb
from mathutils import Vector, Matrix, Euler

AQUI = os.path.dirname(os.path.abspath(__file__))
FPS, VOLTA = 30, 20.0
FONTE = os.path.join(AQUI, '..', 'fonte', 'fonts', 'InterDisplay-Bold.otf')
TEX = os.path.join(AQUI, 'tex')
rnd = random.Random(9)
clamp = lambda x, a=0.0, b=1.0: min(b, max(a, x))
mix = lambda a, b, u: a + (b - a) * u
suave = lambda u: (lambda v: v * v * (3 - 2 * v))(clamp(u))
sai = lambda u: 1 - (1 - clamp(u)) ** 4
mola = lambda u: 0.0 if u <= 0 else 1.0 if u >= 1 else 1 - math.exp(-6 * u) * math.cos(u * 9) * (1 - u ** 3)
def lin(h):  # cor sRGB em hexadecimal para linear
    c = [int(h[i:i + 2], 16) / 255 for i in (1, 3, 5)]
    return tuple(v / 12.92 if v <= .04045 else ((v + .055) / 1.055) ** 2.4 for v in c)
def mixc(a, b, u): return tuple(mix(x, y, u) for x, y in zip(a, b))
TINTA, AZUL, BRANCO = lin('#0B1528'), lin('#1577F5'), lin('#FFFFFF')

# ---------------------------------------------------------------- cena vazia
bpy.ops.wm.read_factory_settings(use_empty=True)
cena = bpy.context.scene
col = cena.collection

# ---------------------------------------------------------------- materiais
def mat(nome, **k):
    m = bpy.data.materials.new(nome)
    if not m.node_tree: m.use_nodes = True
    b = m.node_tree.nodes['Principled BSDF']
    for n, v in k.items():
        b.inputs[n.replace('_', ' ')].default_value = (*v, 1) if isinstance(v, tuple) and len(v) == 3 else v
    return m, m.node_tree, b
def mat_cor(nome, **k):  # cor pelo objeto; o alfa do objeto é o brilho próprio
    m, t, b = mat(nome, **k)
    o = t.nodes.new('ShaderNodeObjectInfo')
    t.links.new(o.outputs['Color'], b.inputs['Base Color']); t.links.new(o.outputs['Color'], b.inputs['Emission Color']); t.links.new(o.outputs['Alpha'], b.inputs['Emission Strength'])
    return m
def mat_img(nome, img, brilho=.0, **k):
    m, t, b = mat(nome, **k)
    i = t.nodes.new('ShaderNodeTexImage'); i.image = bpy.data.images.load(os.path.join(TEX, img + '.png'), check_existing=True); i.extension = 'EXTEND'
    t.links.new(i.outputs['Color'], b.inputs['Base Color'])
    if brilho: t.links.new(i.outputs['Color'], b.inputs['Emission Color']); b.inputs['Emission Strength'].default_value = brilho
    return m
LETRA = mat_cor('letra', Roughness=.34, Specular_IOR_Level=.35, Coat_Weight=.3, Coat_Roughness=.08)
FOSCO = mat_cor('fosco', Roughness=.5)
LIQ = mat_cor('liquido', Roughness=.15, Coat_Weight=1.0)
VIDRO, _, vb = mat('vidro', Base_Color=(.80, .91, 1.0), Roughness=.03, Transmission_Weight=1.0, IOR=1.3)
VAZUL, _, _ = mat('vidro azul', Base_Color=lin('#6FB6FF'), Roughness=.04, Transmission_Weight=1.0, IOR=1.25)
BOLHA = mat_cor('bolha', Roughness=.35)

# ---------------------------------------------------------------- malhas
def objeto(nome, malha, m=None):
    o = bpy.data.objects.new(nome, malha); col.objects.link(o); o.rotation_mode = 'XYZ'
    if m: malha.materials.clear(); malha.materials.append(m)
    return o
def assar(o, ang=35):  # curva ou modificador para malha
    dg = bpy.context.evaluated_depsgraph_get(); me = bpy.data.meshes.new_from_object(o.evaluated_get(dg)); bpy.data.objects.remove(o)
    for p in me.polygons: p.use_smooth = True
    me.set_sharp_from_angle(angle=math.radians(ang)); return me
_hb = hb.Font(hb.Face(open(FONTE, 'rb').read())); UPM = _hb.face.upem
FT = bpy.data.fonts.load(FONTE)
CAP = .7275
def medidas(txt, tam, aperto=-.012):
    b = hb.Buffer(); b.add_str(txt); b.guess_segment_properties(); hb.shape(_hb, b); x, r = 0, []
    for p in b.glyph_positions: r.append(x * tam); x += p.x_advance / UPM + aperto
    return r, (x - aperto) * tam
_letras, _rz = {}, []
def _razao():  # altura de maiúscula da fonte sobre a que o Blender desenha com corpo 1
    if not _rz:
        c = bpy.data.curves.new('h', 'FONT'); c.font = FT; c.body = 'H'; c.size = 1; o = bpy.data.objects.new('h', c); col.objects.link(o); m = assar(o); _rz.append(CAP / max(v.co.y for v in m.vertices)); print('razão', _rz)
    return _rz[0]
def letra(ch, tam, fundo=.36, chanfro=.028):
    k = (ch, round(tam, 3), fundo)
    if k not in _letras:
        c = bpy.data.curves.new('t', 'FONT'); c.font = FT; c.body = ch; c.size = tam; c.extrude = fundo; c.bevel_depth = chanfro; c.bevel_resolution = 3; c.resolution_u = 10; c.offset = -chanfro * .55
        o = bpy.data.objects.new('t', c); col.objects.link(o); me = assar(o); me.transform(Matrix.Rotation(math.pi / 2, 4, 'X') @ Matrix.Diagonal((_razao(), _razao(), 1, 1))); _letras[k] = me
    return _letras[k].copy()
def centrar(me):  # origem no centro da base, para girar e amassar com naturalidade
    v = np.empty(len(me.vertices) * 3); me.vertices.foreach_get('co', v); v = v.reshape(-1, 3); cx = (v[:, 0].min() + v[:, 0].max()) / 2; me.transform(Matrix.Translation((-cx, 0, 0))); return cx, v[:, 0].max() - v[:, 0].min()
def caixa(w, d, h, r=.08, seg=4):  # base na origem, centrada em x e y
    me = bpy.data.meshes.new('c'); x, y = w / 2, d / 2
    me.from_pydata([(-x, -y, 0), (x, -y, 0), (x, y, 0), (-x, y, 0), (-x, -y, h), (x, -y, h), (x, y, h), (-x, y, h)], [], [(0, 3, 2, 1), (4, 5, 6, 7), (0, 1, 5, 4), (1, 2, 6, 5), (2, 3, 7, 6), (3, 0, 4, 7)])
    o = bpy.data.objects.new('c', me); col.objects.link(o); b = o.modifiers.new('b', 'BEVEL'); b.width = r; b.segments = seg; b.limit_method = 'NONE'; return assar(o, 50)
def frente(me, w, h, mfr, folga=0.0):  # a face da frente (y mínimo) recebe a imagem, mapeada pela posição
    me.materials.append(mfr); uv = me.uv_layers.new(name='uv'); vs = me.vertices
    for p in me.polygons:
        if p.normal.y < -.9: p.material_index = 1
        for li in p.loop_indices: c = vs[me.loops[li].vertex_index].co; uv.data[li].uv = ((c.x + w / 2 - folga) / (w - 2 * folga), (c.z - folga) / (h - 2 * folga))
def bezier(sub, extr, bev, res=12):  # contornos fechados: lista de pontos (alça esq., ponto, alça dir.)
    c = bpy.data.curves.new('b', 'CURVE'); c.dimensions = '2D'; c.fill_mode = 'BOTH'; c.extrude = extr; c.bevel_depth = bev; c.bevel_resolution = 3; c.resolution_u = res
    for pts in sub:
        s = c.splines.new('BEZIER'); s.bezier_points.add(len(pts) - 1); s.use_cyclic_u = True
        for q, (a, p, b) in zip(s.bezier_points, pts): q.handle_left_type = q.handle_right_type = 'FREE'; q.handle_left, q.co, q.handle_right = (*a, 0), (*p, 0), (*b, 0)
    o = bpy.data.objects.new('b', c); col.objects.link(o); me = assar(o); me.transform(Matrix.Rotation(math.pi / 2, 4, 'X')); return me

# ---------------------------------------------------------------- o ícone oficial, em relevo
ICONE = 1.16; ESC = ICONE / 464
def svg(d):  # M, H, V, L, C e Z absolutos, como em assets/src/t9boost.svg
    tk = d.replace(',', ' ').split(); subs, i, cur, seg = [], 0, None, None; P = lambda x, y: ((x - 256) * ESC, (256 - y) * ESC)
    while i < len(tk):
        c = tk[i]; i += 1
        if c == 'M': cur = (float(tk[i]), float(tk[i + 1])); i += 2; seg = [[cur, cur, cur]]
        elif c in 'HVL':
            n = (float(tk[i]), cur[1]) if c == 'H' else (cur[0], float(tk[i])) if c == 'V' else (float(tk[i]), float(tk[i + 1])); i += 2 if c == 'L' else 1; seg.append([n, n, n]); cur = n
        elif c == 'C':
            while i < len(tk) and tk[i] not in 'MHVLCZ':
                a, b, n = [(float(tk[i + j]), float(tk[i + j + 1])) for j in (0, 2, 4)]; i += 6; seg[-1][2] = a; seg.append([b, n, n]); cur = n
        elif c == 'Z':
            if math.dist(seg[0][1], seg[-1][1]) < .01 and len(seg) > 2: seg[0][0] = seg[-1][0]; seg.pop()
            subs.append([[P(*q) for q in s] for s in seg])
    return subs
def degrade(nome, cores, z0, z1, brilho=.0, luz_=1.0, **k):  # brilho = cor exata da marca; luz_ = parte que responde à iluminação
    m, t, b = mat(nome, **k); tc = t.nodes.new('ShaderNodeTexCoord'); sx = t.nodes.new('ShaderNodeSeparateXYZ'); mr = t.nodes.new('ShaderNodeMapRange'); cr = t.nodes.new('ShaderNodeValToRGB')
    mr.inputs['From Min'].default_value, mr.inputs['From Max'].default_value = z0, z1; e = cr.color_ramp.elements
    while len(e) < len(cores): e.new(.5)
    for i, (p, c) in enumerate(cores): e[i].position = p; e[i].color = (*lin(c), 1)
    t.links.new(tc.outputs['Object'], sx.inputs[0]); t.links.new(sx.outputs['Z'], mr.inputs['Value']); t.links.new(mr.outputs[0], cr.inputs[0]); vm = t.nodes.new('ShaderNodeVectorMath'); vm.operation = 'SCALE'; vm.inputs['Scale'].default_value = luz_; t.links.new(cr.outputs[0], vm.inputs[0]); t.links.new(vm.outputs[0], b.inputs['Base Color'])
    if brilho: t.links.new(cr.outputs[0], b.inputs['Emission Color']); b.inputs['Emission Strength'].default_value = brilho
    return m
def icone():
    r, a, k = 112, 232, 112 * .5523; L, R = 256 - a, 256 + a
    corpo = svg(f'M {L + r} {L} H {R - r} C {R - r + k} {L} {R} {L + r - k} {R} {L + r} V {R - r} C {R} {R - r + k} {R - r + k} {R} {R - r} {R} H {L + r} C {L + r - k} {R} {L} {R - r + k} {L} {R - r} V {L + r} C {L} {L + r - k} {L + r - k} {L} {L + r} {L} Z')
    h = ICONE / 2; pai = bpy.data.objects.new('heroi', None); col.objects.link(pai); g = bpy.data.objects.new('giro', None); col.objects.link(g); g.parent = pai
    cp = objeto('corpo', bezier(corpo, .17, .055), degrade('corpo', [(0, '#0A0C10'), (.55, '#1B1E26'), (1, '#3A3F4B')], -h, h, .55, .30, Roughness=.34, Specular_IOR_Level=.3, Coat_Weight=.45, Coat_Roughness=.05)); cp.parent = g
    te = objeto('T', bezier(svg('M 104 142 H 262 L 246 198 H 203 V 370 H 143 V 198 H 88 Z'), .03, .012), degrade('T', [(0, '#C9D2E0'), (1, '#FFFFFF')], -.3, .3, .72, .22, Roughness=.3, Specular_IOR_Level=.2)); te.location.y = -.245; te.parent = g
    no = objeto('9', bezier(svg('M 334 136 C 390 136 432 178 432 236 C 432 262 424 284 410 306 L 368 370 H 296 L 337 312 C 336 312 335 312 334 312 C 284 312 242 276 242 224 C 242 174 282 136 334 136 Z M 337 188 C 314 188 298 204 298 225 C 298 246 314 262 337 262 C 360 262 376 246 376 225 C 376 204 360 188 337 188 Z'), .03, .012), degrade('9', [(0, '#0A4FE0'), (.5, '#1E8BFF'), (1, '#5CC2FF')], -.3, .3, .80, .16, Roughness=.3, Specular_IOR_Level=.2, Coat_Weight=.2)); no.location.y = -.247; no.parent = g
    return pai, g
HEROI, GIRO = icone()

# ---------------------------------------------------------------- cenário
# Cada peça tem uma função do tempo. A volta seguinte é a mesma pista mais adiante, com o relógio atrasado de uma volta.
PECAS = []
def peca(me, m, fn, x, extra=None): PECAS.append(dict(me=me, m=m, fn=fn, x=x, extra=extra))
BASE, ALT, TAM = .14, 1.12, 1.12 / CAP  # base das palavras, altura das maiúsculas, corpo da fonte
TOPO = BASE + ALT
def palavra(txt, x0, tam=TAM, fundo=.36):
    xs, w = medidas(txt, tam); r = []
    for ch, dx in zip(txt, xs):
        me = letra(ch, tam, fundo); cx, lw = centrar(me); r.append((me, x0 + dx + cx, lw))
    return r, w
VAO = 1.75
X = {}
# larguras primeiro, para posicionar tudo em sequência
x = 3.0
X['limpa'] = x; w = medidas('LIMPA', TAM)[1]; X['limpa1'] = x + w; x += w + VAO
BW, BH = 3.55, .955; X['botao'] = x + BW / 2; x += BW + .35
X['otimiza'] = x; w = medidas('OTIMIZA', TAM)[1]; X['otimiza1'] = x + w; x += w + VAO
TF = TAM * 1.0; X['fps'] = x; w = medidas('FPS', TF)[1]; w = medidas('FPS', TF, .12)[1]; X['fps1'] = x + w; x += w + VAO
KW, KV = 2.35, .16; X['tecla'] = [x + KW / 2 + i * (KW + KV) for i in range(3)]; x += 3 * KW + 2 * KV + VAO
TT = TAM * .80; X['temp'] = x; w = medidas('TEMPERATURA', TT)[1]; X['temp1'] = x + w; x += w + VAO
X['casa'] = x + ICONE / 2; x += ICONE + .30; X['nome'] = x; w = medidas('T9Boost', TAM)[1]; X['nome1'] = x + w; x += w + .95
MW, MH = 3.8, 1.953; X['tela'] = x + MW / 2; x += MW + VAO
L = x - 3.0; COMPR = L
TOPOT = BASE + TT * CAP; RT = .17; RAIL = TOPOT + RT * 2 + .03

# ---------------------------------------------------------------- caminho do ícone: (início, fim, tipo, x0, z0, x1, z1, altura, giros)
S = []
def salto(t0, t1, x1, z1, h=.9, g=1): a = S[-1]; S.append((t0, t1, 'j', a[5], a[6], x1, z1, h, g))
def fica(t1): a = S[-1]; S.append((a[1], t1, 'r', a[5], a[6], a[5], a[6], 0, 0))
def desliza(t1, x1): a = S[-1]; S.append((a[1], t1, 'd', a[5], a[6], x1, a[6], 0, 0))
wl = X['limpa1'] - X['limpa']; ZT = BASE + MH
S.append((19.40 - VOLTA, .36, 'j', X['tela'] - L, ZT, X['limpa'] + wl * .10, TOPO, .62, 1))
fica(.46); salto(.46, .98, X['limpa'] + wl * .48, TOPO, .75, 1); fica(1.08); salto(1.08, 1.60, X['limpa'] + wl * .87, TOPO, .75, 1); fica(2.62)
salto(2.62, 3.30, X['botao'] - .2, BASE + BH, .95, 1); fica(3.62); salto(3.62, 4.05, X['otimiza'] + .45, TOPO, .5, 0); desliza(5.55, X['otimiza1'] - .55); fica(5.70)
salto(5.70, 6.35, X['fps'] + .3, TOPO, .9, 1); desliza(7.95, X['fps1'] - .35); fica(8.12)
salto(8.12, 8.78, X['tecla'][0], TOPO, .95, 1); fica(8.98); salto(8.98, 9.60, X['tecla'][1], TOPO, .95, 1); fica(9.80); salto(9.80, 10.42, X['tecla'][2], TOPO, .95, 1); fica(11.12)
salto(11.12, 11.82, X['temp'] + .55, RAIL, .85, 1); desliza(14.30, X['temp1'] - .5); fica(14.50)
salto(14.50, 15.24, X['casa'], BASE, .85, 1); fica(17.28); salto(17.28, 18.40, X['tela'], ZT, .62, 1); fica(19.40)
S.append((19.40, VOLTA + .36, 'j', X['tela'], ZT, S[0][5] + L, TOPO, .62, 1))
POUSOS = [(s[1], s[5], s[6]) for s in S if s[2] == 'j']
PRESSAO = {'botao': 3.30, 'teclas': [8.78, 9.60, 10.42]}
def heroi(t):
    n = math.floor(t / VOLTA); t -= n * VOLTA
    s = next((s for s in S if s[0] <= t < s[1]), S[-1]); t0, t1, tp, x0, z0, x1, z1, h, g = s; u = (t - t0) / (t1 - t0); x, z, gy, sx, sz, tomb = x0, z0, 0, 1, 1, 0
    if tp == 'j':
        x = mix(x0, x1, u ** 1.35 if z0 < BASE + .1 else u); top = max(z0, z1) + h; # parábola que passa pelos dois apoios e pelo topo
        a, b = math.sqrt(top - z0), math.sqrt(top - z1); k = a / (a + b); z = top - (top - z0) * ((u - k) / k) ** 2 if u < k else top - (top - z1) * ((u - k) / (1 - k)) ** 2
        gy = g * TAU * suave((u - .06) / .86); e = .13 * abs(u - k) * 2 * math.sin(math.pi * clamp(u)) if not g else .05; sz = 1 + e; sx = 1 - e * .6
        if not g: tomb = .16 * math.sin(math.pi * u)
    if tp == 'd':
        v = lambda q: .12 * q + .88 * suave(q); x = mix(x0, x1, v(u)); tomb = -.13 * math.sin(math.pi * clamp(u)) + .05 * math.sin(math.pi * 2 * u)
    # amassa ao pousar e agacha antes de saltar
    for tl, _, _ in POUSOS:
        for tt in (t - tl, t - tl + VOLTA):
            if 0 <= tt < .6: q = .30 * math.exp(-tt * 9) * math.cos(tt * 25); sz *= 1 - q; sx *= 1 + q * .62
    if tp != 'j':
        nx = next((s2 for s2 in S if s2[2] == 'j' and s2[0] >= t - 1e-6), None)
        if nx and nx[0] - t < .15: q = .20 * math.sin(math.pi / 2 * (1 - (nx[0] - t) / .15)); sz *= 1 - q; sx *= 1 + q * .5
    if tp == 'r': tomb += .035 * math.sin((t - t0) * 6) * math.exp(-(t - t0) * 1.2)
    guin = .20 * math.sin(TAU * t / VOLTA * 9) + (.55 * math.sin(math.pi * clamp((t - 15.75) / 1.3)) if 15.75 < t < 17.05 else 0)
    return x + n * L, z, gy + tomb, guin, sx, sz
TAU = math.tau
def frente_y(t): t %= VOLTA; return -.02 - (1.15 * math.sin(math.pi * clamp((t - 17.28) / .70)) if 17.28 < t < 17.98 else 0)
def baque(t, x, z=None, raio=.9, f=.11):  # a peça afunda quando o ícone pousa perto
    r = 0
    for tl, px, pz in POUSOS:
        for tt, qx in ((t - tl, px), (t - tl + VOLTA, px - L)):
            d = abs(x - qx)
            if d < raio * 2 and 0 <= tt < 1.2: r -= f * math.exp(-(d / raio) ** 2) * math.exp(-tt * 5.5) * math.cos(tt * 19)
    return r
def quando(xc, t0, t1):  # instante em que o ícone passa por x, dentro de um trecho
    a, b = t0, t1
    for _ in range(30): m = (a + b) / 2; (a, b) = (m, b) if heroi(m)[0] < xc else (a, m)
    return a

# 1. LIMPA: a pilha de arquivos cobre a palavra
ls, _ = palavra('LIMPA', X['limpa'])
for i, (me, lx, lw) in enumerate(ls):
    th = [.40, .62, .98, 1.25, 1.55][i]
    def fn(t, lx=lx, th=th): u = clamp((t - th) / .55); return (lx, 0, BASE + baque(t, lx)), (0, 0, 0), (1, 1, 1), (*mixc(TINTA, AZUL, suave(u)), .0 + .10 * suave(u))
    peca(me, LETRA, fn, lx)
LARG = dict(usuario=527, windows=560, erros=581, sistema=644, falhas=0, comp=0, downloads=0, drivers=0, shaders=0)
nomes = ['comp', 'usuario', 'sistema', 'shaders', 'windows', 'falhas', 'erros', 'drivers', 'downloads']
mats = {n: mat_img('rot ' + n, n, .12, Roughness=.45) for n in nomes + ['mb']}
def bloco(n, x, y, z, rz=0., ry=0., h=.46, prof=.5):
    im = bpy.data.images[n + '.png'] if n + '.png' in bpy.data.images else None; w = im.size[0] / im.size[1] * h
    me = caixa(w, prof, h, .05, 3); me.materials.append(FOSCO); frente(me, w, h, mats[n]); me.transform(Matrix.Translation((0, 0, -h / 2)))
    i = len(PECAS); zc = z + h / 2; xr = x - X['limpa']; hx = [wl * .10, wl * .48, wl * .87]; j = min(range(3), key=lambda q: abs(hx[q] - xr) + (0 if xr <= hx[q] + .9 else .4)); d = abs(xr - hx[j]); th = [.36, .98, 1.60][j] - .03 + d * .045
    R = random.Random(i * 7 + 3); v = ((xr - hx[j]) * 1.7 + R.uniform(.4, 2.6), (R.uniform(-5.5, -2.0) if y < -.2 else R.uniform(-2.5, 5.5)), R.uniform(3.4, 6.6)); g = [R.uniform(-8, 8) for _ in range(3)]
    tom = R.choice([lin('#C9DAF2'), lin('#BBD0EE'), lin('#D3E0F4')])
    def fn(t, x=x, y=y, zc=zc, th=th, v=v, g=g, rz=rz, ry=ry):
        q = t - th
        if q <= 0: tr = .012 * math.sin(t * 40 + i) * clamp(1 + q / .25) if q > -.25 else 0; return (x + tr, y, zc), (0, ry, rz), (1, 1, 1), (*tom, .0)
        s = 1 - suave((q - .52) / .42); return (x + v[0] * q, y + v[1] * q, max(.18, zc + v[2] * q - 6.2 * q * q)), (g[0] * q, ry + g[1] * q, rz + g[2] * q), (max(s, 1e-3),) * 3, (*tom, .0)
    peca(me, None, fn, x)
for n in nomes + ['mb']: bpy.data.images[n + '.png'].name = n + '.png'
xl = X['limpa']
H = .46
for (n, dx, z, rz, ry) in [('falhas', 1.35, 0, .05, 0), ('downloads', 5.35, 0, -.04, 0), ('usuario', 1.0, H, -.07, 0), ('sistema', 4.75, H, .05, 0), ('windows', 1.85, 2 * H, .06, .02), ('erros', 5.05, 2 * H, -.06, -.02)]:
    bloco(n, xl + dx - .25, -.85, z, rz, ry)
for (n, dx, z, rz, ry) in [('erros', 1.3, 0, .08, 0), ('usuario', 4.6, 0, -.09, 0), ('falhas', 2.9, H, -.05, .02)]:
    bloco(n, xl + dx - .1, -.05, TOPO + z, rz, ry)
bloco('mb', xl + 3.0, -.1, TOPO + 2 * H, .08, .03, .74, .6)

# 2. OTIMIZA: o botão real aciona, e as letras tortas se encaixam
me = caixa(BW, .85, BH, .17, 6); me.materials.append(LETRA); frente(me, BW, BH, mat_img('b analisar', 'analisar', .22, Roughness=.25, Coat_Weight=.6), .0)
def fn(t): q = t - PRESSAO['botao']; d = -.17 * math.exp(-q * 4) * (1 - math.exp(-q * 40)) if q > 0 else 0; return (X['botao'], 0, BASE + d), (0, 0, 0), (1, 1, 1), (*lin('#0E6FE6'), .05)
peca(me, None, fn, X['botao'])
ls, _ = palavra('OTIMIZA', X['otimiza'])
torto = [(.34, .26, .3), (-.20, -.30, -.25), (.52, .20, .35), (-.12, -.22, .2), (.30, .34, -.3), (-.22, -.28, .3), (.44, .24, -.35)]
for i, (me, lx, lw) in enumerate(ls):
    dz, ry, rz = torto[i]
    def fn(t, lx=lx, dz=dz, ry=ry, rz=rz, i=i):
        u = mola((t - PRESSAO['botao'] - .06 - i * .075) / .62); k = 1 - u; c = suave((t - PRESSAO['botao'] - .10 - i * .075) / .3); b = .05 * math.sin(t * 2.6 + i * 1.7) * (1 - c)
        return (lx, .25 * k * (-1) ** i, BASE + max(dz + b, -.10) * k + baque(t, lx, f=.05)), (0, ry * k, rz * k), (1, 1, 1), (*mixc(TINTA, AZUL, c), .10 * c)
    peca(me, LETRA, fn, lx)

# 3. FPS: quadro a quadro
xs, _ = medidas('FPS', TF, .12)
for i, (ch, dx) in enumerate(zip('FPS', xs)):
    me = letra(ch, TF); cx, lw = centrar(me); lx = X['fps'] + dx + cx; tq = quando(lx, 6.35, 7.95)
    def fn(t, lx=lx, tq=tq): c = suave((t - tq + .1) / .3); return (lx, 0, BASE + baque(t, lx, f=.05)), (0, 0, 0), (1, 1, 1), (*mixc(TINTA, AZUL, c), .10 * c)
    peca(me, LETRA, fn, lx)
def moldura(w, h, r, esp):
    k = r * .5523; a, b = w / 2, h / 2; p = [(-a + r, -b, -a + r - k, -b, a - r, -b), None]
    pts = [((-a + r - k, -b), (-a + r, -b), (-a + r, -b)), ((a - r, -b), (a - r, -b), (a - r + k, -b)), ((a, -b + r - k), (a, -b + r), (a, -b + r)), ((a, b - r), (a, b - r), (a, b - r + k)), ((a - r + k, b), (a - r, b), (a - r, b)), ((-a + r, b), (-a + r, b), (-a + r - k, b)), ((-a, b - r + k), (-a, b - r), (-a, b - r)), ((-a, -b + r), (-a, -b + r), (-a, -b + r - k))]
    c = bpy.data.curves.new('m', 'CURVE'); c.dimensions = '3D'; c.bevel_depth = esp; c.bevel_resolution = 5; c.resolution_u = 10; s = c.splines.new('BEZIER'); s.bezier_points.add(7); s.use_cyclic_u = True
    for q, (l, m, n) in zip(s.bezier_points, pts): q.handle_left_type = q.handle_right_type = 'FREE'; q.handle_left, q.co, q.handle_right = (l[0], 0, l[1]), (m[0], 0, m[1]), (n[0], 0, n[1])
    o = bpy.data.objects.new('m', c); col.objects.link(o); return assar(o, 180)
NQ = 6
for i in range(NQ):
    qx = mix(X['fps'] + .25, X['fps1'] + .15, i / (NQ - 1)); tq = quando(min(qx, X['fps1'] - .36), 6.30, 7.95) if i else 6.33
    me = moldura(1.62, 1.62, .34, .045)
    def fn(t, qx=qx, tq=tq, i=i):
        q = t - tq; ac = math.exp(-q * 3.2) if q > 0 else suave((q + .10) / .10); s = 1 + .16 * (math.exp(-q * 6) * math.cos(q * 18) if q > 0 else 0)
        return (qx, 0, TOPO + ICONE * .5 + .02 + .03 * math.sin(t * 2 + i)), (0, 0, math.radians(58)), (s, s, s), (*mixc(lin('#5DB0FF'), lin('#1E8BFF'), ac), .25 + 2.2 * ac)
    peca(me, LIQ, fn, qx)

# 4. CPU, GPU e RAM: teclas
for i, n in enumerate(('CPU', 'GPU', 'RAM')):
    kx = X['tecla'][i]; tp = PRESSAO['teclas'][i]; me = caixa(KW, 1.5, ALT, .20, 7)
    def pos(t, tp=tp): q = t - tp; return -.24 * (math.exp(-q * 3.6) * (.55 + .45 * math.cos(q * 15))) if q > 0 else 0
    def fn(t, kx=kx, tp=tp, pos=pos): c = suave((t - tp) / .16); return (kx, 0, BASE + pos(t)), (0, 0, 0), (1, 1, 1), (*mixc(lin('#B9D3F5'), AZUL, c), .16 * c)
    peca(me, LETRA, fn, kx)
    tk = 1.02; xs, w = medidas(n, tk)
    for ch, dx in zip(n, xs):
        me = letra(ch, tk, .02, .012); cx, lw = centrar(me); lx = kx - w / 2 + dx + cx
        def fn(t, lx=lx, tp=tp, pos=pos): c = suave((t - tp) / .16); return (lx, -.765, BASE + (ALT - tk * CAP) / 2 + pos(t)), (0, 0, 0), (1, 1, 1), (*mixc(TINTA, BRANCO, c), .5 * c)
        peca(me, LETRA, fn, lx)

# 5. TEMPERATURA: o trilho é o termômetro
FRIO, SOL, MORNO, QUENTE = lin('#1FC777'), lin('#FFD21F'), lin('#FF8A1C'), lin('#F0322E')
def calor(u): return mixc(FRIO, SOL, suave(u / .33)) if u < .33 else mixc(SOL, MORNO, suave((u - .33) / .27)) if u < .6 else mixc(MORNO, QUENTE, suave((u - .6) / .3))
ls, _ = palavra('TEMPERATURA', X['temp'], TT)
for i, (me, lx, lw) in enumerate(ls):
    tq = quando(clamp(lx, X['temp'] + .56, X['temp1'] - .51), 11.82, 14.30) if i else 11.86; cl = mixc(MORNO, QUENTE, suave(i / 9))
    def fn(t, lx=lx, tq=tq, cl=cl): c = suave((t - tq + .05) / .35); return (lx, 0, BASE + baque(t, lx, f=.05)), (0, 0, 0), (1, 1, 1), (*mixc(TINTA, cl, c), .35 * c)
    peca(me, LETRA, fn, lx)
def capsula(comp, r, n=40):
    c = bpy.data.curves.new('m', 'CURVE'); c.dimensions = '3D'; c.bevel_depth = 1.0; c.bevel_resolution = 10; s = c.splines.new('POLY'); m = 12; ps = [(r - r * math.cos(math.pi / 2 * k / m), r * math.sin(math.pi / 2 * k / m)) for k in range(m + 1)]; ps += [(comp - a, b) for a, b in reversed(ps)]
    s.points.add(len(ps) - 1)
    for q, (a, b) in zip(s.points, ps): q.co = (a, 0, 0, 1); q.radius = max(b, 1e-3)
    o = bpy.data.objects.new('m', c); col.objects.link(o); return assar(o, 180)
xa, xb = X['temp'] + .05, X['temp1'] + .10; zr = TOPOT + RT + .03
peca(capsula(xb - xa, RT), VIDRO, lambda t: ((xa, 0, zr), (0, 0, 0), (1, 1, 1), (1, 1, 1, 0)), xa)
def liq(t):
    hx = heroi(clamp(t, 11.82, 14.30))[0]; u = (hx - xa) / (xb - xa); return hx, clamp(u)
def fn(t): hx, u = liq(t); k = suave((t - 11.7) / .15); return (xa + .05, 0, zr), (0, 0, 0), (max(.02, (hx + .2 - xa) / 1.0 * k), 1, 1), (*calor(u), .9)
peca(capsula(1.0, RT * .62), LIQ, fn, xa)
me = bpy.data.meshes.new('e'); import bmesh; bm = bmesh.new(); bmesh.ops.create_uvsphere(bm, u_segments=48, v_segments=24, radius=1); bm.to_mesh(me); bm.free(); [setattr(p, 'use_smooth', True) for p in me.polygons]; ESFERA = me
def fn(t): _, u = liq(t); s = .33 * (1 + .06 * math.sin(t * 7)); return (xa - .12, 0, zr), (0, 0, 0), (s, s, s), (*calor(u), .8)
peca(ESFERA.copy(), LIQ, fn, xa)
AW, AH = 5.9, .637; me = caixa(AW, .16, AH, .07, 5); me.materials.append(FOSCO); frente(me, AW, AH, mat_img('alerta', 'alerta2', 0, Roughness=.45), .0)
def fn(t): u = mola((t - 13.45) / .6); return (X['temp'] + 4.0, .15, RAIL + .22 + (1 - u) * -.9), ((1 - u) * -1.2, 0, .06), (max(u, 1e-3),) * 3, (1, 1, 1, .1)
peca(me, None, fn, X['temp'] + 4.0)

# 6. T9Boost
ls, _ = palavra('T9Boost', X['nome'])
for i, (me, lx, lw) in enumerate(ls):
    cor = AZUL if i < 2 else TINTA
    def fn(t, lx=lx, i=i, cor=cor): u = mola((t - 15.20 - i * .05) / .6); return (lx, 0, BASE + (1 - u) * -.42 + (.03 * math.sin(t * 3 - i * .6))), ((1 - u) * -.55, 0, 0), (1, 1, 1), (*cor, .10 if i < 2 else 0)
    peca(me, LETRA, fn, lx)
me = caixa(MW, .20, MH, .085, 5); me.materials.append(FOSCO); frente(me, MW, MH, mat_img('app', 'app2', 0, Roughness=.35), .0)
peca(me, None, lambda t: ((X['tela'], 0, BASE + baque(t, X['tela'], f=.08)), (0, 0, -.16), (1, 1, 1), (*lin('#10141F'), 0)), X['tela'])

# fundo: esferas azuis bem fora de foco
for i in range(11):
    bx = L * (i + rnd.uniform(.1, .7)) / 11; r = rnd.uniform(.6, 1.9); y = rnd.uniform(8, 14); z = rnd.uniform(.2, 4.6); c = rnd.choice(['#BFE0FF', '#7FC0FF', '#D6EBFF', '#9BD0FF']); f = rnd.randint(1, 3); fa = rnd.random() * TAU
    peca(ESFERA.copy(), BOLHA, lambda t, bx=bx, y=y, z=z, r=r, c=lin(c), f=f, fa=fa: ((bx, y, z + .35 * math.sin(TAU * f * t / VOLTA + fa)), (0, 0, 0), (r, r, r), (*c, .12)), bx)

# ---------------------------------------------------------------- estúdio
def chao():
    n = 24; perfil = [(-30, 0), (9, 0)] + [(9 + 9 * math.sin(math.pi / 2 * k / n), 9 - 9 * math.cos(math.pi / 2 * k / n)) for k in range(1, n + 1)] + [(18, 60)]
    me = bpy.data.meshes.new('chao'); v = [(sx, y, z) for y, z in perfil for sx in (-60, L + 60)]; me.from_pydata(v, [], [(2 * i, 2 * i + 1, 2 * i + 3, 2 * i + 2) for i in range(len(perfil) - 1)]); [setattr(p, 'use_smooth', True) for p in me.polygons]
    m, _, b = mat('chao', Base_Color=lin('#F4F8FF'), Roughness=.42, Specular_IOR_Level=.35, Emission_Color=lin('#E9F3FF'), Emission_Strength=.17); objeto('chao', me, m)
chao()
w = bpy.data.worlds.new('w'); cena.world = w
if not w.node_tree: w.use_nodes = True
bg = w.node_tree.nodes['Background']; bg.inputs[0].default_value = (*lin('#EFF6FF'), 1); bg.inputs[1].default_value = float(os.environ.get('CEU', .7))
CAM = bpy.data.objects.new('cam', bpy.data.cameras.new('cam')); col.objects.link(CAM); cena.camera = CAM
def luz(nome, tam, forca, cor, pos, alvo):
    d = bpy.data.lights.new(nome, 'AREA'); d.shape = 'RECTANGLE'; d.size, d.size_y = tam; d.energy = forca; d.color = cor; o = bpy.data.objects.new(nome, d); col.objects.link(o); o.location = pos; o.rotation_euler = (Vector(alvo) - Vector(pos)).to_track_quat('-Z', 'Y').to_euler(); o.parent = TRILHO; return o
TRILHO = bpy.data.objects.new('trilho', None); col.objects.link(TRILHO)  # as luzes viajam com a câmera
luz('chave', (5, 4), 900, (1, .985, .96), (-6, -5, 8), (0, 0, 1)); luz('recorte', (9, 3), 420, lin('#BFE0FF'), (5, 6, 7), (0, 0, 1)); luz('frente', (12, 2.5), 130, (1, 1, 1), (3, -12, 3.5), (0, 0, 1))

# ---------------------------------------------------------------- câmera: acompanha sem parar, mais devagar nas palavras
CHAVES = [(1.45, X['limpa'] + wl * .52), (4.35, (X['botao'] - BW / 2 + X['otimiza1']) / 2 + .6), (7.15, (X['fps'] + X['fps1']) / 2), (9.75, X['tecla'][1]), (13.0, (X['temp'] + X['temp1']) / 2 + .2), (16.55, (X['casa'] + X['nome1']) / 2 + .15), (18.75, X['tela'] - .3)]
PAUSA = [.75, .80, .60, .80, .95, .85, .35]  # meia duração do trecho lento em cada palavra
CHAVES = [(a + s_ * p, b + s_ * p * .62) for (a, b), p in zip(CHAVES, PAUSA) for s_ in (-1, 1)]
N = 2400; tt = np.arange(N) * VOLTA / N; kt = [a for a, _ in CHAVES]; kx = [b for _, b in CHAVES]
poli = np.interp(tt, [kt[-1] - VOLTA] + kt + [kt[0] + VOLTA], [kx[-1] - L] + kx + [kx[0] + L]); res = poli - L * tt / VOLTA
fr = np.fft.fftfreq(N, VOLTA / N); res = np.real(np.fft.ifft(np.fft.fft(res) * np.exp(-2 * (math.pi * fr * .30) ** 2)))
def cam_x(t): u = (t % VOLTA) / VOLTA * N; i = int(u); f = u - i; return L * t / VOLTA + mix(res[i % N], res[(i + 1) % N], f)
hz = np.array([heroi(q)[1] for q in tt]); hz = np.real(np.fft.ifft(np.fft.fft(hz) * np.exp(-2 * (math.pi * fr * .30) ** 2)))
def cam_z(t): u = (t % VOLTA) / VOLTA * N; i = int(u); return mix(hz[i % N], hz[(i + 1) % N], u - i)
DIST, LARG_Q = 15.0, 12.9
CAM.data.sensor_width = 36; CAM.data.lens = 36 * DIST / LARG_Q; CAM.data.dof.use_dof = True; CAM.data.dof.aperture_fstop = .11
def camera(t):
    x, z = cam_x(t), 1.50 + .52 * (cam_z(t) - 1.30); dx = .5 * math.sin(TAU * t / VOLTA * 2); p = Vector((x + dx, -DIST, z + 1.75)); a = Vector((x, 0, z)); tr = 0
    for tl, _, _ in POUSOS:
        q = t % VOLTA - tl
        if 0 <= q < .5: tr += .022 * math.exp(-q * 10) * math.cos(q * 40)
    p.z += tr; a.z += tr; return p, (a - p).to_track_quat('-Z', 'Y').to_euler(), (a - p).length

# ---------------------------------------------------------------- animação gravada quadro a quadro
from bpy_extras import anim_utils
def gravar(idb, quadros, canais):
    ad = idb.animation_data_create(); ac = bpy.data.actions.new(idb.name); sl = ac.slots.new(idb.id_type, idb.name); ad.action = ac; ad.action_slot = sl; cb = anim_utils.action_ensure_channelbag_for_slot(ac, sl)
    q = np.asarray(quadros, dtype=np.float32)
    for (path, i), v in canais.items():
        v = np.asarray(v, dtype=np.float32)
        if np.ptp(v) < 1e-7:
            alvo = getattr(idb, path)
            if i < 0: setattr(idb, path, float(v[0]))
            else: alvo[i] = float(v[0])
            continue
        fc = cb.fcurves.new(path, index=max(i, 0)); fc.keyframe_points.add(len(q)); co = np.empty(len(q) * 2, np.float32); co[0::2] = q; co[1::2] = v; fc.keyframe_points.foreach_set('co', co); fc.keyframe_points.foreach_set('interpolation', np.full(len(q), 1, np.int32)); fc.update()
def xyz(path, a): a = np.asarray(a); return {(path, i): a[:, i] for i in range(a.shape[1])}
def animar(fs):
    fs = sorted(set(fs)); T = [f / FPS for f in fs]; xs = [cam_x(t) for t in T]; lo, hi = min(xs) - 9, max(xs) + 9; n = 0
    for p in PECAS:
        for k in (-1, 0, 1):
            alcance = 14 if p['m'] is BOLHA else 4 if p['m'] in (VIDRO,) else 3
            comp = 9 if p['m'] is VIDRO or p['me'].name.startswith('m') else 0
            if p['x'] + k * L + comp < lo - alcance or p['x'] + k * L > hi + alcance: continue
            o = bpy.data.objects.new('p', p['me']); col.objects.link(o)
            if p['m']: p['me'].materials.clear(); p['me'].materials.append(p['m'])
            e = [p['fn'](t - k * VOLTA) for t in T]; loc = np.array([q[0] for q in e], float); loc[:, 0] += k * L
            gravar(o, fs, {**xyz('location', loc), **xyz('rotation_euler', [q[1] for q in e]), **xyz('scale', [q[2] for q in e]), **xyz('color', [q[3] for q in e])}); n += 1
    h = [heroi(t) for t in T]
    # o apoio é a base do ícone; o giro é em torno do centro
    gravar(HEROI, fs, {**xyz('location', [(q[0], frente_y(t), q[1]) for q, t in zip(h, T)]), **xyz('scale', [(q[4], q[4], q[5]) for q in h])})
    giro = np.unwrap([q[2] for q in h])  # sem o salto de 360° para 0° no pouso, que o desfoque de movimento mostraria como uma volta
    gravar(GIRO, fs, {**xyz('location', [(0, 0, ICONE / 2)] * len(h)), **xyz('rotation_euler', np.column_stack([np.zeros(len(h)), giro, [q[3] for q in h]]))})
    c = [camera(t) for t in T]; gravar(CAM, fs, {**xyz('location', [q[0] for q in c]), **xyz('rotation_euler', [q[1] for q in c])}); CAM.data.dof.focus_distance = DIST + .1
    gravar(TRILHO, fs, {('location', 0): [cam_x(t) for t in T]}); return n

# ---------------------------------------------------------------- render
def ajustar(am, esc):
    r = cena.render; r.engine = 'CYCLES'; c = cena.cycles; c.device = 'CPU'; r.resolution_x, r.resolution_y = 1080, 300; r.resolution_percentage = int(esc * 100); r.fps = FPS
    c.samples = am; c.use_adaptive_sampling = True; c.adaptive_threshold = .03; c.use_denoising = True; c.denoiser = 'OPENIMAGEDENOISE'; c.denoising_quality = os.environ.get('LIMPO', 'HIGH'); c.denoising_prefilter = 'ACCURATE'; c.max_bounces = 7; c.transmission_bounces = 6; c.diffuse_bounces = 2; c.glossy_bounces = 3; c.caustics_reflective = c.caustics_refractive = False; c.sample_clamp_indirect = 4
    r.use_motion_blur = True; r.motion_blur_shutter = .42; r.use_persistent_data = True; cena.view_settings.view_transform = os.environ.get('VISTA', 'Standard'); cena.view_settings.exposure = EXPO; r.image_settings.file_format = 'PNG'; r.image_settings.color_mode = 'RGB'; r.image_settings.compression = 15
EXPO = float(os.environ.get('EXPO', 0))
if __name__ == '__main__':
    if os.environ.get('FIOS'): cena.render.threads_mode = 'FIXED'; cena.render.threads = int(os.environ['FIOS'])
    q, pasta = sys.argv[1], sys.argv[2]; am = int(sys.argv[3]) if len(sys.argv) > 3 else 32; esc = float(sys.argv[4]) if len(sys.argv) > 4 else 1.0
    fs = list(range(*map(int, q.split('-')))) if '-' in q else [int(v) for v in q.split(',')]; os.makedirs(pasta, exist_ok=True); ajustar(am, esc)
    if '-' in q: animar(range(fs[0] - 1, fs[-1] + 2)); lote = [fs]
    else: animar([f + d for f in fs for d in (-1, 0, 1)])
    print('comprimento', round(L, 2), 'peças', len(PECAS), flush=True)
    for f in fs:
        if os.path.exists(os.path.join(pasta, f'{f:04d}.png')): continue  # retoma de onde parou
        t = time.time(); cena.frame_set(f); cena.render.filepath = os.path.join(pasta, f'{f:04d}.png'); bpy.ops.render.render(write_still=True); print('quadro', f, round(time.time() - t, 1), flush=True)
