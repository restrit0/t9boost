import io,struct,sys
import numpy as np
from PIL import Image
out=sys.argv[1]
acc=None;n=0
# Grão mínimo e fixo, igual nos três canais: evita faixas nos degradês escuros sem pulsar nos quadros-chave.
grain=np.random.default_rng(9).normal(0,.5,(300,1080,1))
with open(out,'wb') as o:
    while h:=sys.stdin.buffer.read(8):
        size,sub=struct.unpack('<II',h)
        a=np.asarray(Image.open(io.BytesIO(sys.stdin.buffer.read(size))).convert('RGB'),np.float32)
        acc=a if acc is None else acc+a;n+=1
        if n==sub:
            m=(acc/sub).reshape(300,2,1080,2,3).mean((1,3))
            m+=grain
            o.write(np.clip(m+.5,0,255).astype(np.uint8).tobytes());acc=None;n=0
