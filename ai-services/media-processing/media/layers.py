"""Renderiza as camadas reutilizáveis de um tema: cenário, corpos, mãos, cabeças em 9 rotações, olhos e bocas.

Uso: AMN_THEME=themes/x.json AMN_LAYERS=assets/x python -m media.layers
Retoma onde parou. Demora cerca de 20 minutos por tema em dois núcleos de CPU.
"""
import json, os, sys, cv2
exec(compile(open(os.path.join(os.path.dirname(__file__), 'studio.py'), encoding='utf-8').read(), 'studio.py', 'exec'))
OUT = os.environ['AMN_LAYERS']
os.makedirs(OUT, exist_ok=True)
from bpy_extras.object_utils import world_to_camera_view as w2c
box={}
def render(name,b=None,sp=24,alpha=True,dn=True):
    R.film_transparent=alpha;S.cycles.samples=sp;S.cycles.use_denoising=dn
    R.image_settings.color_mode='RGBA' if alpha else 'RGB'
    if b:
        R.use_border=True;R.use_crop_to_border=True
        x0,y0,x1,y1=b;R.border_min_x=x0/1920;R.border_max_x=x1/1920;R.border_min_y=1-y1/1080;R.border_max_y=1-y0/1080
    else:R.use_border=False
    box[name]=b or (0,0,1920,1080);final=f'{OUT}/{name}.webp'
    if not os.path.exists(final):
        R.filepath=os.path.abspath(f'{OUT}/_tmp.png');bpy.ops.render.render(write_still=True)
        image=cv2.imread(R.filepath,-1);cv2.imwrite(final+'.part.webp',image,[cv2.IMWRITE_WEBP_QUALITY,101 if alpha else 92]);os.replace(final+'.part.webp',final)
def bbox(objs,m=26):
    X=[];Y=[]
    bpy.context.view_layer.update()
    for o in objs:
        for v in o.data.vertices[:][::3]:
            p=w2c(S,S.camera,o.matrix_world@v.co);X.append(p.x*1920);Y.append((1-p.y)*1080)
    return(max(0,int(min(X)-m)),max(0,int(min(Y)-m)),min(1920,int(max(X)+m)),min(1080,int(max(Y)+m)))
def show(vis,only=False,gone=()):
    vs=set(vis);g=set(gone)
    for o in everything:
        o.hide_render=(o in g) or (only and o not in vs);o.visible_camera=o in vs
for shot,ch in(('wide',(('A',N,1),('B',T,-1))),('cuA',(('A',N,1),)),('cuB',(('B',T,-1),))):
    S.camera=CAM[shot]
    off=set()
    if shot!='wide':
        o=T if shot=='cuA' else N;off=set(o['head']+o['eo']+o['ec']+o['mo']+o['body']+sum(o['hands'],[]))
    extra=[o for P in(N,T) for o in P['ec']+P['mo'][1:]]
    gone=off|set(extra)
    for n,P,sgn in ch:P['h'].rotation_euler[2]=math.radians(14*sgn)
    show(st+desk,gone=gone);render(shot+'_plate',None,28,False)
    show(desk,gone=gone);render(shot+'_desk',bbox(desk) if shot=='wide' else (0,860,1920,1080),24)
    for n,P,sgn in ch:
        show(P['body'],gone=gone);render(f'{shot}_{n}_body',bbox(P['body']),32)
        for i,h in enumerate(P['hands']):show(h,gone=gone);render(f'{shot}_{n}_hand{i}',bbox(h),32)
        allh=P['head']+P['eo']+P['ec']+P['mo'];feat=P['eo']+P['ec']+P['mo']
        bb=None
        for a in YAW:
            P['h'].rotation_euler[2]=math.radians(a*sgn);q=bbox(P['head']);bb=q if bb is None else(min(bb[0],q[0]),min(bb[1],q[1]),max(bb[2],q[2]),max(bb[3],q[3]))
        for yi,a in enumerate(YAW):
            P['h'].rotation_euler[2]=math.radians(a*sgn)
            show(P['head'],gone=off|set(feat));render(f'{shot}_{n}_y{yi}_head',bb,28)
            for k,g in [('eo',P['eo']),('ec',P['ec'])]+[('m%d'%i,[m]) for i,m in enumerate(P['mo'])]:
                show(g,only=True);render(f'{shot}_{n}_y{yi}_{k}',bb,8,True,False)
os.path.exists(f'{OUT}/_tmp.png') and os.remove(f'{OUT}/_tmp.png')
# O índice só é escrito no fim: a sua existência quer dizer que o tema está completo.
json.dump(box,open(f'{OUT}/box.json','w'))
print('Tema completo:',len(box),'camadas')
