"""Just enough glTF binary reading and writing for tools/fix_models.py: one mesh, one primitive, interleaved vertices."""
import struct, json, numpy as np
CT={5126:np.float32,5125:np.uint32,5123:np.uint16,5121:np.uint8}
NC={'SCALAR':1,'VEC2':2,'VEC3':3,'VEC4':4}
def load(path):
    b=open(path,'rb').read()
    jl=struct.unpack_from('<I',b,12)[0]
    j=json.loads(b[20:20+jl]); bin_off=20+jl+8
    binlen=struct.unpack_from('<I',b,20+jl)[0]
    data=bytearray(b[bin_off:bin_off+binlen])
    return j,data
def acc(j,data,i):
    a=j['accessors'][i]; bv=j['bufferViews'][a['bufferView']]
    off=bv.get('byteOffset',0)+a.get('byteOffset',0)
    n=NC[a['type']]; dt=CT[a['componentType']]
    st=bv.get('byteStride',0); isz=np.dtype(dt).itemsize*n
    if st and st!=isz:
        raw=np.frombuffer(bytes(data),dtype=np.uint8,count=st*(a['count']-1)+isz,offset=off)
        rows=np.lib.stride_tricks.as_strided(raw,shape=(a['count'],isz),strides=(st,1)).copy()
        arr=rows.view(dt).reshape(-1)
    else:
        arr=np.frombuffer(bytes(data),dtype=dt,count=a['count']*n,offset=off)
    return arr.reshape(-1,n) if n>1 else arr
def mesh(j,data):
    p=j['meshes'][0]['primitives'][0]
    P=acc(j,data,p['attributes']['POSITION']); I=acc(j,data,p['indices'])
    return p,P,I
def save(path,j,data):
    js=json.dumps(j,separators=(',',':')).encode()
    js+=b' '*((4-len(js)%4)%4)
    data=bytes(data); data+=b'\0'*((4-len(data)%4)%4)
    out=struct.pack('<III',0x46546C67,2,12+8+len(js)+8+len(data))
    out+=struct.pack('<II',len(js),0x4E4F534A)+js+struct.pack('<II',len(data),0x004E4942)+data
    open(path,'wb').write(out)

def components(P,I,tol=1e-4):
    # weld by position, then union-find over triangles
    key=np.round(P/tol).astype(np.int64)
    _,pid=np.unique(key,axis=0,return_inverse=True)
    pid=pid.reshape(-1)
    par=np.arange(pid.max()+1)
    def f(x):
        while par[x]!=x:
            par[x]=par[par[x]]; x=par[x]
        return x
    for a,b,c in pid[I.reshape(-1,3)]:
        ra,rb,rc=f(a),f(b),f(c)
        par[rb]=ra; par[f(rc)]=ra
    roots=np.array([f(x) for x in pid[I.reshape(-1,3)][:,0]])
    return roots

def rebuild(j,d,prim,newI,newV):
    """Replace the primitive's index data and its interleaved vertex data (rows of float32), repacking the buffer."""
    ia=j['accessors'][prim['indices']]
    pa=j['accessors'][prim['attributes']['POSITION']]
    ivw=ia['bufferView']; vvw=pa['bufferView']
    views=[]
    for k,bv in enumerate(j['bufferViews']):
        o=bv.get('byteOffset',0)
        views.append(bytes(d[o:o+bv['byteLength']]))
    if newV.shape[0] > 65535:
        newI=newI.astype(np.uint32); ia['componentType']=5125
    else:
        newI=newI.astype(ia['componentType']==5125 and np.uint32 or np.uint16)
    views[ivw]=newI.tobytes(); ia['count']=int(newI.size)
    views[vvw]=newV.astype(np.float32).tobytes()
    n=newV.shape[0]
    for k,a in enumerate(j['accessors']):
        if a.get('bufferView')==vvw: a['count']=n
    P=newV[:,0:3]; pa['min']=[float(x) for x in P.min(0)]; pa['max']=[float(x) for x in P.max(0)]
    out=bytearray()
    for k,v in enumerate(views):
        while len(out)%4: out.append(0)
        j['bufferViews'][k]['byteOffset']=len(out); j['bufferViews'][k]['byteLength']=len(v)
        out+=v
    j['buffers'][0]['byteLength']=len(out)
    return out

def verts(j,d,prim):
    pa=j['accessors'][prim['attributes']['POSITION']]
    bv=j['bufferViews'][pa['bufferView']]
    st=bv['byteStride']; assert st==32, st
    o=bv.get('byteOffset',0)
    return np.frombuffer(bytes(d[o:o+st*pa['count']]),dtype=np.float32).reshape(-1,8).copy()
