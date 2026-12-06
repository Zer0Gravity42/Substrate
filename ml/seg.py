import cv2, numpy as np, os, glob, json
RAW=r'C:\MiningTraining\raw'
LABELS={'argo-fov85-0001':'11,700','argo-fov85-0002':'3,400','argo-fov85-0003':'21,350','argo-fov85-0004':'3,200',
'argo-fov85-0006':'7,200','argo-fov85-0007':'14,400','argo-fov85-0008':'15,600','argo-fov85-0009':'3,400','argo-fov85-0010':'17,080',
'argo-fov85-0028':'7,080','argo-fov85-0029':'21,500','argo-fov85-0032':'3,885','argo-fov85-0033':'21,500','argo-fov85-0034':'7,080',
'argo-fov85-0037':'17,140','argo-fov85-0038':'11,520','argo-fov85-0039':'11,520','argo-fov85-0040':'21,200','argo-fov85-0041':'17,020',
'argo-fov85-0042':'21,500','argo-fov85-0043':'33,065','argo-fov85-0069':'16,960','argo-fov85-0070':'16,960'}
def locate(img):
    H,W=img.shape[:2]; s=H/2160.0
    x0,x1,y0,y1=int(1600*s),int(2300*s),int(640*s),int(790*s)
    roi=img[y0:y1,x0:x1]
    hsv=cv2.cvtColor(roi,cv2.COLOR_BGR2HSV)
    m=((hsv[...,0]>=3)&(hsv[...,0]<=22)&(hsv[...,1]>=130)&(hsv[...,2]>=150)).astype(np.uint8)
    n,lab,st,cen=cv2.connectedComponentsWithStats(m,8)
    best=None
    for i in range(1,n):
        x,y,w,h,a=st[i]
        if 16*s<=w<=45*s and 20*s<=h<=50*s and a>=120*s*s:
            if best is None or a>best[4]: best=(x,y,w,h,a)
    if best is None: return None
    px,py,pw,ph,_=best
    # digits: bright, low-saturation pixels right of the pin, rows near the pin
    gx0=px+pw+int(4*s); gx1=min(roi.shape[1],px+pw+int(260*s)); gy0=max(0,py-int(6*s)); gy1=min(roi.shape[0],py+ph+int(6*s))
    band=roi[gy0:gy1,gx0:gx1]; hb=cv2.cvtColor(band,cv2.COLOR_BGR2HSV)
    v=hb[...,2].astype(np.float32); sat=hb[...,1].astype(np.float32)
    # threshold learnt from the plate: bright and unsaturated
    thr=max(150, np.percentile(v,60)+40)
    g=((v>=thr)&(sat<=120)).astype(np.uint8)
    n2,lab2,st2,cen2=cv2.connectedComponentsWithStats(g,8)
    comps=[]
    for i in range(1,n2):
        x,y,w,h,a=st2[i]
        if h>=10*s and h<=30*s and w<=24*s and a>=6: comps.append((x,y,w,h,a))
        elif h<10*s and a>=4 and y>band.shape[0]*0.45: comps.append((x,y,w,h,a))  # comma candidate
    comps.sort()
    return dict(pin=(px+x0,py+y0,pw,ph),band=(gx0+x0,gy0+y0),comps=comps,gmask=g)
if __name__=='__main__':
    ok=0
    for name,lab in LABELS.items():
        img=cv2.imread(os.path.join(RAW,name+'.png'))
        r=locate(img)
        want=len(lab)
        got=len(r['comps']) if r else None
        flag='OK' if got==want else 'MISMATCH'
        ok+= got==want
        print(name,lab,'pin',None if r is None else r['pin'],'comps',got,flag)
    print(ok,'/',len(LABELS))
    tl=['0011','0012','0013','0016','0019','0022','0025','0030','0035','0044','0047','0050','0055','0060','0066','0073']
    fp=0
    for n in tl:
        r=locate(cv2.imread(os.path.join(RAW,f'argo-fov85-{n}.png')))
        if r and len(r['comps'])>=3: fp+=1; print('FALSE POSITIVE',n,r['pin'],len(r['comps']))
    print('tagless false positives',fp)
