// Desenha os ícones do T9Boost e grava os .ico. Arte própria, sem arquivos de terceiros.
// Uso: node assets/icones/gerar.js [pasta das amostras]
const { chromium } = require('playwright');
const fs = require('fs'), path = require('path');
const destino = path.join(__dirname, '../../src/T9Boost.App/Assets/Icones');
const amostras = process.argv[2];
const lados = [16, 20, 24, 32, 40, 48, 64, 96, 128, 256];

const grad = (id, cores, x2 = 0, y2 = 1) => `<linearGradient id="${id}" x1="0" y1="0" x2="${x2}" y2="${y2}">${cores.map((c, i) => `<stop offset="${i / (cores.length - 1)}" stop-color="${c}"/>`).join('')}</linearGradient>`;
const comum = grad('luz', ['#ffffff', '#ffffff00']) + grad('papel', ['#ffffff', '#e9edf3']) + grad('metal', ['#f7f9fb', '#c3cad4']) + grad('metal2', ['#d9dee6', '#98a2b0']);
const sombra = (s, cor = '#0a1a33', op = .28) => s >= 48 ? `<filter id="sombra" x="-20%" y="-20%" width="140%" height="150%"><feDropShadow dx="0" dy="5" stdDeviation="5" flood-color="${cor}" flood-opacity="${op}"/></filter>` : '<filter id="sombra"><feOffset/></filter>';

// Símbolos em uma caixa de 100 x 100, centrada em 0,0.
const t = (d, w = 9) => `<path d="${d}" fill="none" stroke="currentColor" stroke-width="${w}" stroke-linecap="round" stroke-linejoin="round"/>`;
const f = d => `<path d="${d}" fill="currentColor" fill-rule="evenodd"/>`;
const simbolos = {
  baixar: t('M0 -36 V20 M-24 -3 L0 22 L24 -3 M-32 40 H32'),
  documento: f('M-28 -42 H8 L30 -20 V42 H-28Z M-14 -6 V1 H16 V-6Z M-14 10 V17 H16 V10Z M-14 26 V33 H8 V26Z'),
  mesa: f('M-44 -32 H44 A8 8 0 0 1 52 -24 V24 A8 8 0 0 1 44 32 H-44 A8 8 0 0 1 -52 24 V-24 A8 8 0 0 1 -44 -32Z M-42 -22 V10 H42 V-22Z M-18 17 V24 H18 V17Z'),
  imagem: f('M-38 -34 H38 A9 9 0 0 1 47 -25 V25 A9 9 0 0 1 38 34 H-38 A9 9 0 0 1 -47 25 V-25 A9 9 0 0 1 -38 -34Z M-37 24 H37 L14 -10 L-4 14 L-15 2Z M-22 -22 a8 8 0 1 0 .1 0Z'),
  musica: f('M-14 -34 L36 -44 V22 A15 13 0 1 1 26 10 V-20 L-4 -14 V32 A15 13 0 1 1 -14 20Z'),
  video: f('M-40 -30 H14 A9 9 0 0 1 23 -21 V21 A9 9 0 0 1 14 30 H-40 A9 9 0 0 1 -49 21 V-21 A9 9 0 0 1 -40 -30Z M30 -9 L50 -23 V23 L30 9Z'),
  casa: f('M0 -44 L50 -2 L42 7 L36 2 V40 H11 V12 H-11 V40 H-36 V2 L-42 7 L-50 -2Z'),
  engrenagem: (() => { let d = ''; for (let i = 0; i < 16; i++) { const a = i * Math.PI / 8, r = i % 2 ? 33 : 45; for (const o of [-.13, .13]) d += `${d ? 'L' : 'M'}${(r * Math.cos(a + o)).toFixed(1)} ${(r * Math.sin(a + o)).toFixed(1)} `; } return f(d + 'Z M15 0 A15 15 0 1 0 -15 0 A15 15 0 1 0 15 0Z'); })(),
  terminal: t('M-34 -22 L-12 0 L-34 22 M0 26 H34'),
  cubos: f('M-38 -38 H-4 V-4 H-38Z M4 -38 H38 V-4 H4Z M-38 4 H-4 V38 H-38Z M4 4 H38 V38 H4Z'),
  codigo: t('M-20 -26 L-44 0 L-20 26 M20 -26 L44 0 L20 26 M8 -34 L-8 34', 8),
  linhas: t('M-36 -30 H36 M-36 -10 H36 M-36 10 H36 M-36 30 H8', 7),
};
const simbolo = (nome, x, y, escala, cor, extra = '') => `<g transform="translate(${x} ${y}) scale(${escala})" color="${cor}" ${extra}>${simbolos[nome]}</g>`;

const pasta = (nome, cheia) => s => {
  const mini = s < 32;
  return `<defs>${comum}${grad('tras', ['#3d9bea', '#2a80d6'])}${grad('frente', ['#8fd0fd', '#4fa9f3', '#3c97ea'])}${sombra(s, '#0b2f5c')}</defs>
  <g filter="url(#sombra)">
    <path d="M30 46 H92 C101 46 105 49 111 55 L119 63 C122 66 126 67 131 67 H226 C238 67 246 75 246 87 V196 C246 208 238 216 226 216 H30 C18 216 10 208 10 196 V66 C10 54 18 46 30 46Z" fill="url(#tras)"/>
    ${cheia ? '<path d="M36 74 H220 V130 H36Z" fill="#fff"/><path d="M36 74 H220 V82 H36Z" fill="#dce9f7"/>' : ''}
    <path d="M30 ${cheia ? 94 : 84} H226 C238 ${cheia ? 94 : 84} 246 ${cheia ? 102 : 92} 246 ${cheia ? 114 : 104} V196 C246 208 238 216 226 216 H30 C18 216 10 208 10 196 V${cheia ? 114 : 104} C10 ${cheia ? 102 : 92} 18 ${cheia ? 94 : 84} 30 ${cheia ? 94 : 84}Z" fill="url(#frente)"/>
    ${mini ? '' : `<path d="M14 ${cheia ? 113 : 103} C14 ${cheia ? 103 : 93} 21 ${cheia ? 97 : 87} 30 ${cheia ? 97 : 87} H226 C235 ${cheia ? 97 : 87} 242 ${cheia ? 103 : 93} 242 ${cheia ? 113 : 103}" fill="none" stroke="#fff" stroke-opacity=".6" stroke-width="3"/>`}
  </g>
  ${nome ? (mini ? simbolo(nome, 128, 151, 1.12, '#0f4f96') : simbolo(nome, 128, 152, .86, '#ffffff', 'opacity=".55" transform-origin="0 0"').replace('translate(128 152)', 'translate(128 154.5)') + simbolo(nome, 128, 152, .86, '#1b66b5')) : ''}`;
};

const folha = (nome, cor, rotulo) => s => {
  const mini = s < 32;
  return `<defs>${comum}${grad('dobra', ['#cfd6e0', '#f2f5f9'], 1, 1)}${grad('cor', [cor[0], cor[1]])}${sombra(s)}</defs>
  <g filter="url(#sombra)"><path d="M66 12 H156 L212 68 V228 C212 238 206 244 196 244 H66 C56 244 50 238 50 228 V28 C50 18 56 12 66 12Z" fill="url(#papel)" ${mini ? 'stroke="#8d98a8" stroke-width="9"' : 'stroke="#b9c2ce" stroke-width="2.5"'}/>
  <path d="M156 12 L212 68 H168 C160 68 156 64 156 56Z" fill="url(#dobra)" stroke="${mini ? '#8d98a8' : '#b9c2ce'}" stroke-width="${mini ? 7 : 2.5}" stroke-linejoin="round"/></g>
  ${simbolo(nome, 131, mini || !rotulo ? 152 : 138, mini ? 1.22 : rotulo ? .92 : 1.02, 'url(#cor)').replace('color="url(#cor)"', '').replace(/currentColor/g, cor[1])}
  ${rotulo && !mini ? `<text x="131" y="222" text-anchor="middle" font-family="Inter, DejaVu Sans, sans-serif" font-size="27" font-weight="700" letter-spacing="1.5" fill="${cor[1]}">${rotulo}</text>` : ''}`;
};

const azulejo = (cores, dentro) => s => `<defs>${comum}${grad('fundo', cores)}${sombra(s)}</defs><g filter="url(#sombra)"><rect x="18" y="16" width="220" height="220" rx="52" fill="url(#fundo)"/>${s < 32 ? '' : '<rect x="20" y="18" width="216" height="216" rx="50" fill="none" stroke="url(#luz)" stroke-opacity=".7" stroke-width="3"/>'}</g>${dentro(s)}`;

const disco = (externo, sistema) => s => {
  const mini = s < 32;
  return `<defs>${comum}${grad('tampa', externo ? ['#ffd28a', '#f29a2e'] : ['#f9fafc', '#c9d0d9'])}${grad('base', externo ? ['#e58a1e', '#bd6a0c'] : ['#aeb7c3', '#7f8996'])}${sombra(s)}</defs><g filter="url(#sombra)">
  <path d="M58 48 H198 C207 48 213 52 216 61 L242 146 V188 C242 200 234 208 222 208 H34 C22 208 14 200 14 188 V146 L40 61 C43 52 49 48 58 48Z" fill="url(#tampa)" ${mini && !externo ? 'stroke="#808b99" stroke-width="9"' : ''}/>
  <path d="M14 146 H242 V188 C242 200 234 208 222 208 H34 C22 208 14 200 14 188Z" fill="url(#base)"/>${mini ? '' : '<path d="M16 147.500 H240" stroke="#fff" stroke-opacity=".65" stroke-width="3"/>'}
  <circle cx="212" cy="178" r="${mini ? 15 : 8}" fill="#5ff08c"/>${mini ? '' : '<path d="M42 178 H120" stroke="#000" stroke-opacity=".22" stroke-width="8" stroke-linecap="round"/>'}</g>
  ${sistema ? `<g transform="translate(128 98) scale(${mini ? 1.25 : 1})" fill="#1e86f0"><rect x="-32" y="-32" width="30" height="30" rx="3"/><rect x="2" y="-32" width="30" height="30" rx="3"/><rect x="-32" y="2" width="30" height="30" rx="3"/><rect x="2" y="2" width="30" height="30" rx="3"/></g>` : ''}`;
};

const computador = s => `<defs>${comum}${grad('tela', ['#5bb8ff', '#2b6be6', '#5a3fd6'], 1, 1)}${sombra(s)}</defs><g filter="url(#sombra)">
  <path d="M100 178 H156 L164 226 H92Z" fill="url(#metal2)"/><rect x="74" y="220" width="108" height="14" rx="7" fill="url(#metal)" ${s < 32 ? 'stroke="#808b99" stroke-width="7"' : ''}/>
  <rect x="8" y="24" width="240" height="166" rx="20" fill="url(#metal)" ${s < 32 ? 'stroke="#808b99" stroke-width="8"' : ''}/><rect x="19" y="35" width="218" height="${s < 32 ? 144 : 128}" rx="10" fill="url(#tela)"/></g>
  ${s < 32 ? '' : '<path d="M19 45 A10 10 0 0 1 29 35 H227 A10 10 0 0 1 237 45 V62 C170 66 90 88 19 134Z" fill="#fff" opacity=".18"/><circle cx="128" cy="176.500" r="5" fill="#7f8996"/>'}`;

const lixeira = cheia => s => {
  const mini = s < 32, linha = mini ? 15 : 6;
  return `<defs>${comum}${grad('corpo', ['#f8fafc', '#cfd6df'], 1, 0)}${sombra(s)}</defs><g filter="url(#sombra)">
  ${cheia ? '<path d="M62 62 L84 22 L118 44 L142 12 L170 40 L198 26 L200 66 Z" fill="#fff" stroke="#9aa5b3" stroke-width="' + (mini ? 9 : 4) + '" stroke-linejoin="round"/><path d="M84 22 L100 62 M142 12 L138 62 M170 40 L160 62" stroke="#c0c9d4" stroke-width="4" fill="none"/>' : ''}
  <path d="M44 62 H212 L194 226 C193 236 186 242 176 242 H80 C70 242 63 236 62 226Z" fill="url(#corpo)" fill-opacity="${mini ? 1 : .94}" stroke="#8b96a5" stroke-width="${mini ? 10 : 3}"/>
  <path d="M${mini ? '92 96 L99 208 M164 96 L157 208' : '80 90 L92 216 M112 90 L116 216 M144 90 L140 216 M176 90 L164 216'}" stroke="#8b96a5" stroke-opacity="${mini ? .9 : .6}" stroke-width="${linha}" stroke-linecap="round" fill="none"/>
  <rect x="32" y="50" width="192" height="24" rx="12" fill="url(#metal)" stroke="#8b96a5" stroke-width="${mini ? 10 : 3}"/></g>`;
};

const globo = s => `<g fill="none" stroke="#fff" stroke-width="${s < 32 ? 15 : 9}"><circle cx="128" cy="126" r="66"/><ellipse cx="128" cy="126" rx="29" ry="66"/>${s < 32 ? '<path d="M62 126 H194"/>' : '<path d="M62 126 H194 M72 92 H184 M72 160 H184"/>'}</g>`;
const pessoa = () => '<circle cx="128" cy="98" r="35" fill="#fff"/><path d="M62 194 C62 156 92 142 128 142 C164 142 194 156 194 194 C194 200 190 203 184 203 H72 C66 203 62 200 62 194Z" fill="#fff"/>';

const icones = {
  'pasta': pasta(), 'pasta-cheia': pasta(null, true), 'area-de-trabalho': pasta('mesa'), 'documentos': pasta('documento'), 'downloads': pasta('baixar'), 'imagens': pasta('imagem'), 'musicas': pasta('musica'), 'videos': pasta('video'),
  'computador': computador, 'disco': disco(false, false), 'disco-sistema': disco(false, true), 'disco-externo': disco(true, false), 'lixeira': lixeira(false), 'lixeira-cheia': lixeira(true),
  'usuario': azulejo(['#b7c3d3', '#76879d'], pessoa), 'rede': azulejo(['#5cc3ff', '#1d6fe8'], globo), 'painel': azulejo(['#a3acb9', '#59636f'], s => simbolo('engrenagem', 128, 126, s < 32 ? 1.6 : 1.45, '#fff')), 'inicio': azulejo(['#62c8ff', '#1f7ff0'], s => simbolo('casa', 128, 124, s < 32 ? 1.55 : 1.3, '#fff')),
  'arquivo': folha('linhas', ['#c5cdd8', '#a9b4c2']), 'texto': folha('linhas', ['#7f8b9b', '#66727f'], 'TXT'), 'configuracao': folha('engrenagem', ['#8a95a5', '#66727f']), 'comandos': folha('terminal', ['#4a5563', '#2c343f']), 'sistema': folha('cubos', ['#8a95a5', '#7a8796']),
  'compactado': s => `<defs>${comum}${grad('zip', ['#ffe08a', '#f4b52e'])}${sombra(s)}</defs><g filter="url(#sombra)"><rect x="34" y="16" width="188" height="224" rx="26" fill="url(#zip)"/>${s < 32 ? '' : '<rect x="36" y="18" width="184" height="220" rx="24" fill="none" stroke="#fff" stroke-opacity=".55" stroke-width="3"/>'}</g><g fill="#8a5a06">${[28, 56, 84, 112].map((y, i) => `<rect x="${i % 2 ? 128 : 106}" y="${y}" width="22" height="${s < 32 ? 24 : 15}" rx="2"/>`).join('')}</g><path d="M112 144 H144 L150 196 C150 204 146 208 138 208 H118 C110 208 106 204 106 196Z" fill="#fff" stroke="#8a5a06" stroke-width="${s < 32 ? 12 : 6}"/><rect x="121" y="180" width="14" height="14" rx="3" fill="#8a5a06"/>`,
  'imagem': folha('imagem', ['#5cc3ff', '#1d86e8'], 'IMAGEM'), 'audio': folha('musica', ['#ff7a9c', '#e0305f'], 'ÁUDIO'), 'video': folha('video', ['#a98bff', '#6c43e0'], 'VÍDEO'), 'codigo': folha('codigo', ['#41c79a', '#149066']),
};

function ico(imagens) {
  const cab = Buffer.alloc(6 + 16 * imagens.length); cab.writeUInt16LE(1, 2); cab.writeUInt16LE(imagens.length, 4);
  let pos = cab.length;
  imagens.forEach((im, i) => {
    const o = 6 + 16 * i; cab[o] = cab[o + 1] = im.lado % 256; cab.writeUInt16LE(1, o + 4); cab.writeUInt16LE(32, o + 6); cab.writeUInt32LE(im.dados.length, o + 8); cab.writeUInt32LE(pos, o + 12); pos += im.dados.length;
  });
  return Buffer.concat([cab, ...imagens.map(i => i.dados)]);
}
// Até 48 pixels, bitmap comum, que todo programa lê. Acima disso, PNG.
function bitmap(lado, rgba) {
  const mascara = Math.ceil(lado / 32) * 4, b = Buffer.alloc(40 + lado * lado * 4 + mascara * lado);
  b.writeUInt32LE(40, 0); b.writeInt32LE(lado, 4); b.writeInt32LE(lado * 2, 8); b.writeUInt16LE(1, 12); b.writeUInt16LE(32, 14); b.writeUInt32LE(lado * lado * 4, 20);
  for (let y = 0; y < lado; y++) for (let x = 0; x < lado; x++) {
    const de = ((lado - 1 - y) * lado + x) * 4, para = 40 + (y * lado + x) * 4;
    b[para] = rgba[de + 2]; b[para + 1] = rgba[de + 1]; b[para + 2] = rgba[de]; b[para + 3] = rgba[de + 3];
    if (rgba[de + 3] === 0) b[40 + lado * lado * 4 + y * mascara + (x >> 3)] |= 0x80 >> (x & 7);
  }
  return b;
}

(async () => {
  fs.mkdirSync(destino, { recursive: true });
  const navegador = await chromium.launch(), pagina = await navegador.newPage();
  await pagina.setContent('<canvas></canvas>');
  for (const [nome, desenho] of Object.entries(icones)) {
    const imagens = [];
    for (const lado of lados) {
      const svg = `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 256 256" width="${lado}" height="${lado}">${desenho(lado)}</svg>`;
      const { rgba, png } = await pagina.evaluate(async ({ svg, lado }) => {
        const im = new Image(); im.src = 'data:image/svg+xml;charset=utf-8,' + encodeURIComponent(svg); await im.decode();
        const c = document.querySelector('canvas'); c.width = c.height = lado; const g = c.getContext('2d', { willReadFrequently: true }); g.clearRect(0, 0, lado, lado); g.drawImage(im, 0, 0, lado, lado);
        const bin = a => { let s = ''; for (let i = 0; i < a.length; i += 8192) s += String.fromCharCode(...a.subarray(i, i + 8192)); return btoa(s); };
        return { rgba: bin(new Uint8Array(g.getImageData(0, 0, lado, lado).data.buffer)), png: c.toDataURL('image/png').split(',')[1] };
      }, { svg, lado });
      imagens.push({ lado, png, dados: lado <= 48 ? bitmap(lado, Buffer.from(rgba, 'base64')) : Buffer.from(png, 'base64') });
    }
    fs.writeFileSync(path.join(destino, nome + '.ico'), ico(imagens));
    icones[nome].imagens = imagens;
  }
  if (amostras) for (const [tema, fundo] of [['escuro', '#1c1c1e'], ['claro', '#ffffff']]) {
    const im = (n, l, z = 1) => `<img style="image-rendering:${z > 1 ? 'pixelated' : 'auto'};width:${l * z}px" src="data:image/png;base64,${icones[n].imagens.find(i => i.lado === l).png}">`;
    await pagina.setViewportSize({ width: 1500, height: 1130 });
    await pagina.setContent(`<body style="margin:12px;background:${fundo};font:12px sans-serif;color:#888;display:grid;grid-template-columns:repeat(7,1fr);gap:8px">${Object.keys(icones).map(n => `<div>${im(n, 128)}${im(n, 48)}<br>${im(n, 32)} ${im(n, 16, 3)} ${im(n, 16)} ${n}</div>`).join('')}`);
    await pagina.screenshot({ path: path.join(amostras, `icones-${tema}.png`) });
  }
  await navegador.close();
})();
