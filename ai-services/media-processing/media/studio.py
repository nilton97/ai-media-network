"""Estúdio 3D em Blender: duas personagens originais, cenário e câmaras. As cores e formas vêm do tema (AMN_THEME)."""
import bpy,math,sys,os,random,json
from mathutils import Vector
THEME=json.load(open(os.environ['AMN_THEME'],encoding='utf-8'))
bpy.ops.wm.read_factory_settings(use_empty=True)
S=bpy.context.scene;C=S.collection
def mat(n,c,r=.45,m=0,e=0,coat=0):
    M=bpy.data.materials.new(n);M.use_nodes=True;b=M.node_tree.nodes['Principled BSDF'];I=b.inputs
    I['Base Color'].default_value=(*c,1);I['Roughness'].default_value=r;I['Metallic'].default_value=m
    if coat:I['Coat Weight'].default_value=coat
    if e:I['Emission Color'].default_value=(*c,1);I['Emission Strength'].default_value=e
    return M
def mesh(n,v,f,m,smooth=True,par=None):
    me=bpy.data.meshes.new(n);me.from_pydata(v,[],f);me.update();o=bpy.data.objects.new(n,me);C.objects.link(o);me.materials.append(m)
    if smooth:
        for p in me.polygons:p.use_smooth=True
    o.parent=par;return o
def emp(n,loc,par=None):
    o=bpy.data.objects.new(n,None);C.objects.link(o);o.location=loc;o.parent=par;return o
sg=lambda x,p:math.copysign(abs(x)**p,x)
def sup(n,a,b,c,k,m,par=None,loc=(0,0,0),U=64,W=40,taper=0):
    v=[];f=[];q=2/k
    for j in range(W+1):
        ph=-math.pi/2+math.pi*j/W
        for i in range(U):
            t=2*math.pi*i/U;z=c*sg(math.sin(ph),q);tp=1+taper*z/c
            v.append((a*tp*sg(math.cos(ph),q)*sg(math.cos(t),q),b*tp*sg(math.cos(ph),q)*sg(math.sin(t),q),z))
    for j in range(W):
        for i in range(U):f.append((j*U+i,j*U+(i+1)%U,(j+1)*U+(i+1)%U,(j+1)*U+i))
    o=mesh(n,v,f,m,par=par);o.location=loc;return o
def patch(n,H,fn,off,m,par,cx=0,cz=0,R=14,U=64):
    a,b,c,k=H;v=[];f=[]
    for r in range(R+1):
        for i in range(U):
            x,z=fn(2*math.pi*i/U,r/R);x+=cx;z+=cz
            y=b*max(0,1-abs(x/a)**k-abs(z/c)**k)**(1/k)
            v.append((x,-(y+off),z))
    for r in range(R):
        for i in range(U):f.append((r*U+i,(r+1)*U+i,(r+1)*U+(i+1)%U,r*U+(i+1)%U))
    return mesh(n,v,f,m,par=par)
VIS=[(.105,.012,.05),(.085,.035,.02),(.135,.04,.035),(.12,.085,.01),(.062,.072,0),(.10,.02,.01)]
def ell(w,h,cv=0,k=2):
    q=2/k
    return lambda t,r:(w*r*sg(math.cos(t),q),h*r*sg(math.sin(t),q)+cv*(r*sg(math.cos(t),q))**2)
def char(name,x,shell,acc,glow,H,boxy):
    P={};root=emp(name,(x,0,0))
    ms=mat(name+'s',shell,.32,coat=.5);mv=mat(name+'v',(.012,.016,.03),.12,coat=1);mg=mat(name+'g',glow,.4,e=1.25);ma=mat(name+'a',acc,.3,m=.2,coat=.4)
    h=emp(name+'H',(0,-.05,2.2),root);head=[]
    a,b,c,k=H
    head.append(sup('head',a,b,c,k,ms,h))
    head.append(patch('visor',H,ell(a*.8,c*.66,0,3.6 if boxy else 3),.012,mv,h,cz=-.01))
    for s in(-1,1):
        e=sup('ear',.07,.15,.15,3 if boxy else 2.2,ma,h,(s*(a+.02),0,0),32,20);head.append(e)
    if boxy:
        for s in(-1,1):
            bo=patch('brow',H,ell(.105,.018,0,5),.03,ma,h,cx=s*.2,cz=.235);head.append(bo)
        head.append(sup('cap',.26,.2,.05,4,ma,h,(0,0,c+.02),40,20))
    else:
        rod=sup('rod',.018,.018,.13,4,ma,h,(.0,0,c+.1),16,12);head.append(rod)
        head.append(sup('ball',.075,.075,.075,2,mg,h,(0,0,c+.27),32,20))
    eo=[];ec=[]
    for s in(-1,1):
        eo.append(patch('eye',H,ell(.066,.095,0,4 if boxy else 2),.022,mg,h,cx=s*.19,cz=.08))
        ec.append(patch('eyec',H,ell(.078,.013,-.02),.022,mg,h,cx=s*.19,cz=.07))
    mo=[patch('m%d'%i,H,ell(w,hh,cv),.022,mg,h,cz=-.15-(cv/2)) for i,(w,hh,cv) in enumerate(VIS)]
    body=[sup('torso',.46,.34,.5,2.6 if boxy else 2.1,ms,root,(0,0,1.12),taper=.12),
          patch('chest',(.46,.34,.5,2.6 if boxy else 2.1),ell(.11,.11,0,4 if boxy else 2),.02,mg,emp(name+'c',(0,0,1.12),root),cz=.16),
          sup('collar',.25,.22,.045,2.5,ma,root,(0,0,1.63),48,16)]
    hands=[]
    for s in(-1,1):
        he=emp(name+'h%d'%s,(s*.66,-.42,1.28),root);g=[]
        g.append(sup('palm',.125,.075,.13,2.6,ms,he,U=40,W=24))
        for i,dx in enumerate((-.075,0,.075)):
            g.append(sup('fin',.038,.042,.085,2.4,ms,he,(dx,-.01,.165+(.015 if i==1 else 0)),24,16))
        th=sup('thumb',.036,.04,.08,2.4,ms,he,(-s*.15,-.01,.03),24,16);th.rotation_euler=(0,-s*-.7,0);g.append(th)
        g.append(sup('cuff',.095,.085,.035,3,ma,he,(0,0,-.15),32,14))
        he.rotation_euler=(.15,s*.18,-s*.25);hands.append(g)
    P.update(h=h,head=head,eo=eo,ec=ec,mo=mo,body=body,hands=hands);return P
N=char('N',-1.15,*[tuple(THEME['a'][k]) for k in('shell','accent','glow','head')],THEME['a']['boxy'])
T=char('T',1.15,*[tuple(THEME['b'][k]) for k in('shell','accent','glow','head')],THEME['b']['boxy'])
# set
st=[];floor=mat('fl',(.035,.03,.07),.25);wall=mat('wa',tuple(THEME['wall']),.7);dk=mat('dk',(.05,.045,.09),.3,coat=.6)
st.append(mesh('floor',[(-14,-12,0),(14,-12,0),(14,4,0),(-14,4,0)],[(0,1,2,3)],floor,False))
st.append(mesh('wall',[(-14,4,0),(14,4,0),(14,4,9),(-14,4,9)],[(0,1,2,3)],wall,False))
random.seed(4);pan=[mat('p%d'%i,c,.6) for i,c in enumerate(THEME['panels'])]
for i in range(-9,10):
    for j in range(7):
        d=random.uniform(.02,.22);st.append(sup('t',.33,d,.33,9,random.choice(pan),None,(i*.72,3.95,.45+j*.72),24,12))
e1=mat('e1',tuple(THEME['lightA']),.4,e=2.6);e2=mat('e2',tuple(THEME['lightB']),.4,e=2.6)
def ring(r,x,z,m,th=.035):
    v=[];f=[];n=96
    for i in range(n):
        a=2*math.pi*i/n
        for q in range(8):
            b=2*math.pi*q/8;R=r+th*math.cos(b);v.append((x+R*math.cos(a),3.45+th*math.sin(b),z+R*math.sin(a)))
    for i in range(n):
        for q in range(8):f.append((i*8+q,i*8+(q+1)%8,((i+1)%n)*8+(q+1)%8,((i+1)%n)*8+q))
    return mesh('ring',v,f,m)
st+=[ring(1.25,-1.5,2.35,e1),ring(1.25,1.5,2.35,e2)]
desk=[sup('desk',2.45,.5,.06,5,dk,None,(0,-.95,.86),120,16),sup('dfront',2.1,.32,.42,6,pan[2],None,(0,-.92,.42),120,24),sup('dl',2.16,.335,.018,6,e1,None,(0,-.93,.74),120,10)]
def area(l,t,sz,p,c):
    d=bpy.data.lights.new('a','AREA');d.size=sz;d.energy=p;d.color=c;o=bpy.data.objects.new('a',d);C.objects.link(o);o.location=l;o.rotation_euler=(Vector(t)-Vector(l)).to_track_quat('-Z','Y').to_euler();return o
area((-3.5,-5,5),(0,0,1.8),2.5,330,(1,.95,.9));area((4.5,-4,3.5),(0,0,1.8),3,130,(.75,.82,1))
area((-3.4,2.4,4),(-1.1,0,2),1.2,190,tuple(.3+.7*c for c in THEME['lightA']));area((3.4,2.4,4),(1.1,0,2),1.2,190,tuple(.3+.7*c for c in THEME['lightB']));area((0,1,6.5),(0,3.9,2),3,130,(.55,.45,1))
W=bpy.data.worlds.new('w');S.world=W;W.use_nodes=True;W.node_tree.nodes['Background'].inputs[0].default_value=(.05,.05,.09,1);W.node_tree.nodes['Background'].inputs[1].default_value=.7
def cam(l,t,f):
    d=bpy.data.cameras.new('c');d.lens=f;o=bpy.data.objects.new('c',d);C.objects.link(o);o.location=l;o.rotation_euler=(Vector(t)-Vector(l)).to_track_quat('-Z','Y').to_euler();return o
CAM={'wide':cam((0,-9.2,2.35),(0,0,1.68),50),'cuA':cam((-.75,-6.2,2.15),(-1.0,0,1.88),62),'cuB':cam((.75,-6.2,2.15),(1.0,0,1.88),62)}
R=S.render;R.engine='CYCLES';S.cycles.use_denoising=True;S.cycles.max_bounces=4;S.cycles.seed=1
R.resolution_x=1920;R.resolution_y=1080;R.image_settings.file_format='PNG';S.view_settings.view_transform='AgX';S.view_settings.look='AgX - Medium High Contrast'
R.use_persistent_data=True
YAW=[-6,-1,4,9,14,19,24,29,34]
everything=st+desk+[o for P in(N,T) for o in P['head']+P['eo']+P['ec']+P['mo']+P['body']+sum(P['hands'],[])]
