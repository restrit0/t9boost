const {chromium}=require('playwright');
const orb=(c1,c2,c3,inner)=>`<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 256 256" width="256" height="256"><defs>
<linearGradient id="b" x1=".2" y1="0" x2=".8" y2="1"><stop offset="0" stop-color="${c1}"/><stop offset=".55" stop-color="${c2}"/><stop offset="1" stop-color="${c3}"/></linearGradient>
<linearGradient id="s" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="${c2}"/><stop offset="1" stop-color="#05070b"/></linearGradient>
<linearGradient id="g" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#fff" stop-opacity=".75"/><stop offset="1" stop-color="#fff" stop-opacity="0"/></linearGradient>
<linearGradient id="w" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#fff"/><stop offset="1" stop-color="#d5e3f7"/></linearGradient>
<filter id="d" x="-30%" y="-30%" width="160%" height="170%"><feDropShadow dx="0" dy="14" stdDeviation="12" flood-color="${c3}" flood-opacity=".65"/></filter>
<filter id="i" x="-30%" y="-30%" width="160%" height="170%"><feDropShadow dx="0" dy="6" stdDeviation="4" flood-color="#001" flood-opacity=".45"/></filter></defs>
<g filter="url(#d)" transform="translate(128 118) rotate(-8) skewX(-3)"><rect x="-78" y="-66" width="160" height="160" rx="46" fill="url(#s)"/><rect x="-84" y="-78" width="160" height="160" rx="46" fill="url(#b)"/>
<rect x="-81" y="-75" width="154" height="154" rx="43" fill="none" stroke="url(#g)" stroke-width="4"/><path d="M-70 -30 C-66 -62 -48 -66 -20 -66 H20 C46 -66 58 -60 62 -40 C30 -20 -30 -34 -70 -30Z" fill="#fff" opacity=".13"/>
<g filter="url(#i)" transform="translate(-4 2)">${inner}</g></g></svg>`;
const art={
 boost:orb('#6fd0ff','#1e8bff','#0a3fd0','<path fill="url(#w)" d="M14 -54 L-36 10 H-4 L-14 54 L38 -12 H5 Z"/>'),
 clean:orb('#7af0c0','#1fbf86','#067a58','<path fill="url(#w)" d="M-6 -50 C0 -16 10 -6 44 0 C10 6 0 16 -6 50 C-12 16 -22 6 -56 0 C-22 -6 -12 -16 -6 -50Z"/><path fill="url(#w)" d="M36 -52 C38 -40 42 -36 54 -34 C42 -32 38 -28 36 -16 C34 -28 30 -32 18 -34 C30 -36 34 -40 36 -52Z"/>'),
 game:orb('#c39bff','#7c4dff','#3d1bb8','<path fill="url(#w)" fill-rule="evenodd" d="M-34 -30 H34 C54 -30 62 4 62 24 C62 42 44 46 34 32 L24 18 H-24 L-34 32 C-44 46 -62 42 -62 24 C-62 4 -54 -30 -34 -30Z M-36 -14 V-6 H-44 V4 H-36 V12 H-26 V4 H-18 V-6 H-26 V-14Z M24 2 a6.5 6.5 0 1 0 .1 0Z M38 -14 a6.5 6.5 0 1 0 .1 0Z"/>'),
 files:orb('#ffd98a','#ffa62b','#c25a00','<path fill="url(#w)" fill-rule="evenodd" d="M-44 -34 H-10 L4 -20 H44 C50 -20 54 -16 54 -10 V34 C54 40 50 44 44 44 H-44 C-50 44 -54 40 -54 34 V-24 C-54 -30 -50 -34 -44 -34Z M-4 -10 V14 L14 26 L19 19 L5 9 V-10Z"/>'),
 shield:orb('#9fb4d0','#4d6a94','#1d2f4d','<path fill="url(#w)" fill-rule="evenodd" d="M0 -54 L46 -36 V2 C46 30 24 48 0 56 C-24 48 -46 30 -46 2 V-36Z M-6 24 L28 -12 L19 -20 L-7 7 L-19 -5 L-28 4Z"/>'),
};
(async()=>{const b=await chromium.launch();for(const k in art){const p=await b.newPage({viewport:{width:256,height:256}});await p.setContent('<style>*{margin:0}svg{display:block}</style>'+art[k]);await p.screenshot({path:`/home/user/t9boost/src/T9Boost.App/Assets/art-${k}.png`,omitBackground:true});await p.close();}
const p=await b.newPage({viewport:{width:1280,height:256}});await p.setContent('<body style="margin:0;background:#16191F;display:flex">'+Object.keys(art).map(k=>`<img src="data:image/png;base64,${require('fs').readFileSync('/home/user/t9boost/src/T9Boost.App/Assets/art-'+k+'.png').toString('base64')}">`).join(''));await p.screenshot({path:'/tmp/claude-0/s/090848766092/scratchpad/art.png'});await b.close()})()
