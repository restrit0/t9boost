// node render.js <primeiro> <último> <saída.raw>: subquadros em 2x (obturador de 180 graus), mais densos onde o movimento é rápido.
const {chromium}=require('playwright'),{spawn}=require('child_process'),path=require('path');
const [a,b,out]=process.argv.slice(2);
const sub=f=>{const d=Math.min(...[2,5.2,8.4,11.6,14.8,18].map(c=>{const t=((f/30-c+.5)%20+20)%20;return t}));return d<1?8:d<2?4:2};
(async()=>{const py=spawn('python3',[path.join(__dirname,"mistura.py"),out],{stdio:['pipe','inherit','inherit']});
py.on('exit',c=>{if(c)process.exit(1)});py.stdin.on('error',()=>process.exit(1));
const br=await chromium.launch({args:['--allow-file-access-from-files']}),p=await br.newPage({viewport:{width:1080,height:300},deviceScaleFactor:1});
p.on('pageerror',e=>{console.error(e.message);process.exit(1)});
await p.goto('file://'+path.join(__dirname,'index.html'));await p.evaluate(()=>window.ready);
const cdp=await p.context().newCDPSession(p);
for(let f=+a;f<+b;f++)for(let s=0,n=sub(f);s<n;s++){await p.evaluate(([t,d])=>{window.STEP=d;seek(t)},[(f+(s/n)*.5)/30,.5/30/n]);
const d=Buffer.from((await cdp.send('Page.captureScreenshot',{format:'png',optimizeForSpeed:true,clip:{x:0,y:0,width:1080,height:300,scale:2}})).data,'base64');const h=Buffer.alloc(8);h.writeUInt32LE(d.length);h.writeUInt32LE(n,4);py.stdin.write(h);if(!py.stdin.write(d))await new Promise(r=>py.stdin.once('drain',r))}
py.stdin.end();await br.close();await new Promise(r=>py.on('close',r))})()
