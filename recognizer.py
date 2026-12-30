"""Local visual lookup for MaaPetit. Input: BGR frames scaled to 720p.
No game input, process access or network. Coordinates are viewport-relative.
SPDX-License-Identifier: AGPL-3.0-only
"""
import hashlib
import zipfile
import zlib
import os
import json
from pathlib import Path
import sys

import cv2
import numpy as np

# The embedded Python runs in isolated mode. Only add the adjacent modules.
sys.path.insert(0,str(Path(__file__).resolve().parent))
from collection_view import Collection, FlowerScan, SWATCHES, CropPlants, Flowers, Seeds, shop_areas

cv2.setNumThreads(2)
ROOT = Path(__file__).resolve().parent
PACK_HASH = '80642a1c91049af6f9d3eb87cda268efe8409f62ab3368b62e772efee4a4c838'
BASE = np.array([75, 83, 90])
PANEL = np.array([205, 225, 230])
DISC = np.array([[196,202,203], [186,184,137], [162,128,155], [66,167,205]])
PITCH = 87
VIEWPORTS = {'-': (280,110), 'S': (0,485), 'E': (0,200), 'B': (430,46), 'G': (0,700), 'N': (700,75)}

# Three fixed toolbars. A cropped game window is tested before any atlas
# lookup. The two build screens share controls but have different y anchors.
_Y,_X=np.mgrid[-17:18,-17:18]
_OUTER=(_X**2+_Y**2<17**2) & (_X**2+_Y**2>11**2)
_CENTER=(_X**2+_Y**2<10**2)
_LENS=np.hypot(_X+2,_Y+3)

def toolbar(view, mode):
    w=view.shape[1]
    if mode=='B':
        # Pale bottom search button, dark magnifying glass and panel strip.
        if cv2.countNonZero(near(view[578:631,w-92:w-70],PANEL,24))<=380:
            return False
        # Fractional client scaling can shift the magnifier by 1-2 pixels.
        for dx,dy in ((0,0),(1,2),(-1,1)):
            cut=view[663+dy:698+dy,w-75+dx:w-40+dx]
            grey=cv2.cvtColor(cut,cv2.COLOR_BGR2GRAY)
            if (np.mean(near(cut,PANEL,22)[_OUTER]>0)>.55 and
                    np.mean(grey[(_LENS>6.7)&(_LENS<10)]<140)>.63 and
                    np.mean(grey[_LENS<3.5]>165)>.67):
                return True
        return False
    y=560 if mode=='S' else 270
    # A nested category bar (e.g. Plants > Flowers) raises the main controls.
    return build_controls(view,w,y) or build_controls(view,w,y-43)

def column_score(view):
    # On taller displays a bottom-aligned viewport and a stretched one
    # can share the same search button. Check the spacing of the category
    # icons as well. Include the gaps so an adjacent icon cannot stand in.
    return column_score_from_red(view[:,-69:-45,2])


def column_score_from_red(red):
    column=red<150
    centers=sum(column[y-13:y+14].sum() for y in (215,273,331,390,448,506))
    gaps=sum(column[y-9:y+10].sum() for y in (185,244,302,360,419,477,535))
    return int(centers)-int(gaps)


def bag_column(view):
    return column_score(view)>900


def tall_bag(view,extra):
    """Width-scaled bag: centred tabs, bottom-aligned search, more rows.

    The client may differ from the nominal display by a few pixels. Locate
    the dark lens inside the pale button before checking its ring and hole.
    A truly stretched 16:9 bag has wider spacing between the six tabs.
    """
    tabs=view[extra//2:]
    score=column_score(tabs)
    if score<=900:
        return False
    column=view[:,-69:-45,2]
    flat=cv2.resize(column,(24,round(len(view)*720/(720+extra))))
    if column_score_from_red(flat)>score:
        return False
    bottom=view[extra:]
    if cv2.countNonZero(near(bottom[578:631,-92:-70],PANEL,24))<=380:
        return False
    area=bottom[658:700,-82:-30]
    gray=cv2.cvtColor(area,cv2.COLOR_BGR2GRAY)
    x,y,w,h=cv2.boundingRect(cv2.inRange(gray,0,139))
    if not (23<=w<=32 and 23<=h<=32 and 7<=x<=19 and 3<=y<=15):
        return False
    # The stem runs down and to the right. The hollow is about 10 units
    # from the upper-left corner of the complete dark glyph.
    cx=x+10
    cy=y+10
    patch=gray[cy-12:cy+13,cx-12:cx+13]
    return (patch.shape==(25,25) and (patch[_RING]<140).mean()>.62 and
            (patch[_HOLE]>165).mean()>.70)


_LY,_LX=np.mgrid[-12:13,-12:13]
_RADIUS2=_LX**2+_LY**2
_RING=(_RADIUS2>6**2)&(_RADIUS2<9**2)
_HOLE=_RADIUS2<3**2


def build_controls(view,w,y,align=False):
    hits=0
    for offset in (52,113,174):
        x=w-offset
        part=view[y-17:y+18,x-17:x+18]
        if cv2.countNonZero(near(part,np.array([42,46,53]),22) & _OUTER.astype(np.uint8))<370:
            continue
        tint=near(part,np.array([216,250,255]),38)
        total=cv2.countNonZero(tint)
        if 46<=total<=210 and np.sum(tint[_CENTER]>0)>.83*total:
            if align:
                # A 16:10 fit can move the normal row almost onto the
                # nested one (40 vs 43 units). Check glyph centres too.
                left,top,width,height=cv2.boundingRect(tint[3:-3,3:-3])
                if abs(top+height/2-14)>2 or abs(left+width/2-14)>2.5:
                    continue
            hits+=1
    return hits>=2

def detect_mode(view, current='-'):
    if current in ('S','E','B'):
        return current if toolbar(view,current) else '-'
    for candidate in ('E','S','B'):
        if toolbar(view,candidate):
            return candidate
    return '-'

def near(image, color, tol):
    return cv2.inRange(image, color.astype(float)-tol, color.astype(float)+tol)

def bounds(mask):
    return [cv2.boundingRect(c) for c in cv2.findContours(
        mask, cv2.RETR_EXTERNAL, cv2.CHAIN_APPROX_SIMPLE)[0]]

def phase(values):
    v = np.asarray(values)
    delta = (v[:,None] - v[None,:] + PITCH/2) % PITCH - PITCH/2
    pivot = np.argmax((np.abs(delta)<3).sum(1))
    row = delta[pivot]
    keep = np.abs(row)<3
    return (v[pivot]-np.median(row[keep])) % PITCH, keep.sum()

# In the expanded view a label from the previous frame can cut a tile into
# two components. Fit the periodic rounded sides instead of those components.
_ROWS=np.arange(314,696)%PITCH
_A=np.arange(PITCH)
_D=np.abs((_A[:,None]-_A[None,:]+43)%PITCH-43)
_EDGE=((_D<=23)*1.+(_D<=26)*.8+(_D<=28)*.5)
_SELECTED=np.array([94,103,113])
_NO_FRACTION=np.empty((0,0),np.uint16)
_RAIL_MAP=np.empty((len(_ROWS),14*6,2),np.int16)
_RAIL_MAP[:,:,0]=(np.arange(69,1217,PITCH)[:,None]+np.array([-39,-38,-37,37,38,39])).ravel()
_RAIL_MAP[:,:,1]=np.arange(314,696)[:,None]

def expanded_phase(view,sx=None):
    start=360 if plant_tab(view,'E') else 314
    if sx is None:
        rails=cv2.remap(view,_RAIL_MAP[start-314:],_NO_FRACTION,cv2.INTER_NEAREST)
    else:
        # The first visible column and the number of columns can both change.
        width=view.shape[1]
        centers=np.arange(sx,width,PITCH)
        centers=np.floor(centers[(centers>=65)&(centers<=width-65)]).astype(int)
        if not len(centers):
            return None
        edges=(centers[:,None]+[-39,-38,-37,37,38,39]).ravel()
        rails=np.ascontiguousarray(view[start:696,edges])
    masked=near(rails,BASE,8)|near(rails,_SELECTED,9)
    rows=_ROWS[start-314:]
    profile=np.bincount(rows,masked.mean(1),minlength=PITCH)/np.bincount(rows)
    if np.ptp(profile)<50:
        return None
    return (np.argmax(_EDGE@profile)+.5)%PITCH


def plant_tab(view,mode):
    if mode not in ('E','S'):
        return False
    bar=517 if mode=='S' else 270
    if abs(view.shape[1]-1280)>2:
        # The underline moves as the tab strip reflows. Look for the gold
        # subcategory disc and the flower glyph in the row below instead.
        row=view[bar+35:bar+87]
        gold=cv2.inRange(row,(60,205,237),(138,253,255))
        if not any(42<=w<=52 and 42<=h<=52 for x,y,w,h in bounds(gold)):
            return False
        ivory=cv2.inRange(row,(182,225,235),(245,255,255))
        ink=cv2.inRange(row,(35,51,70),(89,101,124)) & cv2.dilate(gold,np.ones((27,27),np.uint8))
        for glyph in (ivory,ink):
            for x,y,w,h in bounds(glyph):
                if not (21<=w<=26 and 25<=h<=31 and 9<=y<=15):
                    continue
                # A broad blossom, a narrow stem and two leaves.
                shape=glyph[y:y+h,x:x+w]
                if (shape[6].mean()>200 and shape[16].mean()<145 and
                        shape[21].mean()>145):
                    return True
        return False
    return cv2.countNonZero(near(view[bar+14:bar+23,774:822],np.array([96,213,251]),30))>75


def construction(view,mode):
    """Fit the repeating tile edges, not the contents or scroll thumb."""
    w = view.shape[1]
    expanded=mode=='E'
    if expanded and abs(w-1280)<=2:
        sy=expanded_phase(view)
        if sy is not None:
            return cells(view,mode,69.5,sy)
    y0=309 if expanded else 600
    field = view[y0:700]
    mask = near(field, BASE, 7)
    if cv2.countNonZero(mask) < 1350:
        return '', []
    opened = cv2.morphologyEx(mask, cv2.MORPH_OPEN, np.ones((3,3),np.uint8))
    # Labels may cover the first and last three pixels of a tile.
    dynamic=expanded and abs(w-1280)>2
    minimum=42 if dynamic else 69
    boxes = [(x+a/2, y0+y+b/2) for x,y,a,b in bounds(opened)
             if 75<=a<=84 and minimum<=b<=84]
    if not boxes:
        return '', []
    sx, nx = phase([x for x,y in boxes])
    if dynamic:
        sy=expanded_phase(view,sx)
        if sy is not None:
            return cells(view,mode,sx,sy)
        boxes=[(x+a/2, y0+y+b/2) for x,y,a,b in bounds(opened)
               if 75<=a<=84 and 69<=b<=84]
        if not boxes:
            return '', []
    sy, ny = phase([y for x,y in boxes])
    if min(nx,ny)<2 and len(boxes)>3:
        return '', []
    if not expanded and not any(abs(y-650)<4 for x,y in boxes):
        return '', []
    return cells(view,mode,sx,sy)

def cells(view,mode,sx,sy):
    w=view.shape[1]
    if mode=='E':
        # A partly clipped base is fine if the artwork is still visible.
        top=393 if plant_tab(view,mode) else 350
        ys = [sy+i*PITCH for i in range(3,9) if top<=sy+i*PITCH<=668]
        # Columns are pinned to the left of this view. On 16:9 their centres
        # are 69.5 + 87 n. Preserve detected offsets on other aspect ratios.
        if abs(sx-69.5)<1.8:
            sx=69.5
    else:
        ys = [650.]
    # One vectorized check for the two side rails of every visible cell.
    # Horizontal scrolling clips the rounded ends of the compact list.
    positions=[(x,y) for y in ys for x in np.arange(sx,w,PITCH)
               if 65<=x<=w-65]
    if not positions:
        return '',[]
    px,py=np.rint(positions).astype(int).T
    rails=view[py[:,None,None]+np.arange(-21,22,3)[None,:,None],
               px[:,None,None]+np.array([-38,-37,-36,35,36,37])].reshape(len(px),-1,3)
    ordinary=near(rails,BASE,10)
    selected=near(rails,np.array([94,103,113]),12)
    ok=np.maximum(ordinary,selected).mean(1)>121
    normal=ordinary.mean(1)>120
    return mode, [(float(x),float(y),BASE if normal[k] else _SELECTED)
                  for k,(x,y) in enumerate(positions) if ok[k]]

_AY,_AX=np.mgrid[-19:20,-34:35]
_R=np.hypot(_AX,_AY)
_IN=(_R>=23)&(_R<28)
_OUT=(_R>=30)&(_R<34)
_KERNEL=(_OUT/_OUT.sum()-_IN/_IN.sum()).astype(np.float32)
_PEAK=np.ones((27,19),np.uint8)
_ARC_Y,_ARC_X=np.argwhere(_IN)[::6].T

def bag(view,extra=0):
    """Locate circular slots by their exposed left and right arcs.
    The y coordinates of the four columns are slightly different.
    """
    w = view.shape[1]
    left, top = w-430, 46
    field = view[top:640+extra,left:w-90]
    mask = near(field, PANEL, 11)
    if cv2.countNonZero(mask) < mask.size*.18:
        return []
    # A narrow rim just inside the disc and a paper-coloured rim outside.
    # No top/bottom pixels: the labels themselves may be on this capture.
    scores = cv2.matchTemplate(mask.astype(np.float32)/255, _KERNEL, cv2.TM_CCORR)
    yy, xx = np.where((scores>.47) & (scores==cv2.dilate(scores,_PEAK)))
    centers=[]
    mid=360+extra*.5
    for j,i in sorted(zip(yy,xx),key=lambda p:-scores[p]):
        cx,cy = int(left+i+34),int(top+j+19)
        if not 94<=cy<=610+extra or any(abs(cx-a)<34 and abs(cy-b)<40 for a,b in centers):
            continue
        curve = .000203*(cy-mid)**2 - .0123*(cy-mid)
        if min(abs(cx-w+k-curve) for k in (361,292,222,152))>13:
            continue
        centers.append((cx,cy))
    if not centers:
        return []
    # Identical arc pixels and tie order, with a single median call per grid.
    centers.sort(key=lambda p:(p[1],p[0]))
    x,y=np.asarray(centers).T
    samples=view[y[:,None]+(_ARC_Y-19),x[:,None]+(_ARC_X-34)]
    shades=np.median(samples,axis=1)
    dist=np.abs(shades[:,None,:]-DISC).max(axis=2)
    nearest=dist.argmin(axis=1)
    return [(float(cx),float(cy),DISC[k] if dist[i,k]<18 else shades[i])
            for i,((cx,cy),k) in enumerate(zip(centers,nearest))]

CUISINE_FILES=('cuisine_ingredient_icons.npz','cuisine_dish_icons.npz')

def icons(root):
    path = ROOT/'living-icons-80642a1c.npz'
    if hashlib.sha256(path.read_bytes()).hexdigest()!=PACK_HASH:
        raise ValueError('家具服饰识别包校验失败')
    with np.load(path,allow_pickle=False) as pack:
        start = 0
        stream = pack['pictures']
        for name,section,end in zip(pack['names'],pack['section'],pack['ends']):
            if end>start:
                yield str(name), int(section), cv2.imdecode(stream[start:end], -1)
            start = end
    for fn in CUISINE_FILES:
        with np.load(root/'resource'/'data'/fn,allow_pickle=False) as pack:
            for name,image in zip(pack['names'],pack['icons']):
                yield str(name), 2, image

SIDE=18
gy,gx = np.mgrid[:SIDE,:SIDE] + .5
USED = ((gx-9)**2+(gy-9)**2 < 81) & ~((gx>10)&(gy>13)) & ~((gx<5)&(gy<5)) & ~((gx<5)&(gy>13))
def shrink(icon):
    return cv2.resize(icon,(SIDE,SIDE),interpolation=cv2.INTER_AREA)[USED]

INDEX = ROOT/'icon-index-v1.npz'


def icon_inputs(root):
    # Fingerprint the same packaged sources that feed shrink(). A stale or
    # incomplete index is optional and must not disable the normal matcher.
    files=[ROOT/'living-icons-80642a1c.npz'] + [
        root/'resource'/'data'/name for name in CUISINE_FILES]
    hashes=[hashlib.sha256(p.read_bytes()).hexdigest() for p in files]
    if hashes[0]!=PACK_HASH:
        raise ValueError('家具服饰识别包校验失败')
    return hashes


def prepare_icons(root):
    names,kinds,samples=[],[],[]
    for name,kind,image in icons(root):
        if image is None or image.ndim!=3 or image.shape[2]!=4:
            continue
        names.append(name)
        kinds.append(kind)
        samples.append(shrink(image))
    return names,kinds,np.stack(samples)


def read_index(root,index):
    if index.is_file():
        try:
            with np.load(index,allow_pickle=False) as data:
                if data['inputs'].tolist()==icon_inputs(root):
                    names=data['names'].tolist()
                    kinds=data['kinds'].tolist()
                    atlas=data['atlas']
                    if (isinstance(names,list) and isinstance(kinds,list) and names
                            and len(names)==len(kinds) and atlas.dtype==np.uint8
                            and atlas.shape==(len(names),int(USED.sum()),4)):
                        return names,kinds,atlas
        except (OSError,ValueError,TypeError,KeyError,EOFError,zipfile.BadZipFile,zlib.error):
            pass
    return None


def build_index(root):
    names,kinds,atlas=prepare_icons(root)
    np.savez(INDEX,inputs=icon_inputs(root),names=names,kinds=np.array(kinds,np.uint8),atlas=atlas)
    loaded=read_index(root,INDEX)
    if not loaded or loaded[0]!=names or loaded[1]!=kinds or not np.array_equal(loaded[2],atlas):
        raise ValueError('预计算图标与原始图标不一致')


class Matcher:
    def __init__(self, root):
        self.names,self.kinds,self.atlas=read_index(root,INDEX) or prepare_icons(root)
        self.build_ids=np.flatnonzero(np.array(self.kinds)!=1)
        self.cache={}
        self.flowers=Flowers(root/'resource/data')
        self.flowers.load_plants(ROOT/'plants.npz')
        self.seeds=Seeds(ROOT/'seeds.npz')
        self.crops=CropPlants(ROOT/'crops.npz')
        prices=json.loads((root/'resource'/'data'/'material_prices.json').read_text('utf8'))['items']
        self.quality={it['name']:it['quality'] for it in prices if it.get('category')=='crop'}

    def matrix(self,ids,color):
        mat=np.empty((len(ids),self.atlas.shape[1]*3),np.float32)
        energy=np.empty(len(ids),np.float32)
        for i in range(0,len(ids),128):
            tile=self.atlas[ids[i:i+128]].astype(np.float32)
            alpha=tile[:,:,3:]/255
            block=(tile[:,:,:3]*alpha-alpha*color).reshape(len(tile),-1)
            mat[i:i+128]=block
            energy[i:i+128]=np.square(block).sum(1)
        return ids,mat.T,energy

    def index(self,bg,build):
        color=BASE if build else DISC[np.argmin(np.abs(DISC-bg).sum(axis=1))]
        key=tuple(color)
        if key not in self.cache:
            ids=self.build_ids if build else np.arange(len(self.names))
            self.cache[key]=self.matrix(ids,color.astype(np.float32))
        return self.cache[key]

    def card(self,view,x,y):
        # The furniture picture is printed on an ivory card rotated clockwise.
        cell=cv2.getRectSubPix(view,(65,65),(x-.5,y-.5))
        upright=cv2.warpAffine(cell,cv2.getRotationMatrix2D((32,32),16,1),(65,65))
        rim=upright[21:44, [16,48]]
        if (rim[:,:,2]>201).mean()<.78 or (rim[:,:,1]>192).mean()<.75:
            return None
        bg=np.array([226,241,247],np.float32)
        if 'card' not in self.cache:
            ids=np.flatnonzero(np.array(self.kinds)==0)
            self.cache['card']=self.matrix(ids,bg)
        ids,mat,energy=self.cache['card']
        patches=np.stack([shrink(cv2.getRectSubPix(upright,(d,d),(32+dx,32+dy)))
                      for d in (34,36,38) for dx in (-1,0,1) for dy in (-1,0,1)])
        features=(patches.astype(np.float32)-bg).reshape(len(patches),-1)
        sim=(2*(features@mat))/(np.square(features).sum(1)[:,None]+energy[None,:]+1)
        scores=sim.max(0)
        a,b=np.argsort(-scores)[:2]
        if scores[a]>.80 and scores[a]-scores[b]>.045:
            return '创想卡·'+self.names[ids[a]]
        return None

    def match(self,view,mode,slots,debug=False):
        build=mode!='B'
        sizes=(68,70,72) if build else (52,55,58)
        # A dedicated plant sub-category can skip the much larger general atlas.
        plant_page=plant_tab(view,mode)
        found={} if build else self.seeds.identify(view,slots)
        if plant_page:
            found={n:name for n,(name,value) in self.flowers.plants(view,slots,True).items()}
        groups={}
        for n,(x,y,c) in enumerate(slots):
            if n in found:
                continue
            key=0 if build else int(np.argmin(np.abs(DISC-c).sum(axis=1)))
            groups.setdefault(key,[]).append(n)
        for key,indices in groups.items():
            ids,mat,energy=self.index(DISC[key],build)
            samples=[]
            for n in indices:
                x,y,bg=slots[n]
                for side in sizes:
                    tile=cv2.getRectSubPix(view,(side,side),(x-.5,y-.5))
                    samples.append(shrink(tile).astype(np.float32)-bg.astype(np.float32))
            features=np.stack(samples).reshape(len(samples),-1)
            dot=features @ mat
            sim=(2*dot)/(np.square(features).sum(1)[:,None]+energy[None,:]+1)
            best=sim.reshape(len(indices),len(sizes),-1).max(1)
            uncertain=[n for n,scores in zip(indices,best) if not plant_page and scores.max()<.93]
            plants=self.flowers.plants(view,[slots[n] for n in uncertain],build)
            choices={uncertain[p]:v for p,v in plants.items()}
            for n,scores in zip(indices,best):
                if n in choices and choices[n][1]>scores.max()+.025:
                    found[n]=choices[n][0]
                    continue
                top = np.argpartition(-scores,8)[:8]
                x,y,bg=slots[n]
                # Refine close matches at sub-cell offsets, including the
                # effect of rounding when the UI moves or the slot is selected.
                leading=np.sort(scores[top])[-2:]
                if leading[1]<.94 or leading[1]-leading[0]<.065:
                    if not build:
                        card=self.card(view,x,y)
                        if card:
                            found[n]=card
                            continue
                    shifts=[shrink(cv2.getRectSubPix(view,(side,side),(x+dx-.5,y+dy-.5)))
                            for side in sizes for dx in (-1.2,0,1.2) for dy in (-2,-1,0,1,2)]
                    finer=(np.stack(shifts).astype(np.float32)-bg.astype(np.float32)).reshape(len(shifts),-1)
                    fit=2*(finer@mat[:,top])/(np.square(finer).sum(1)[:,None]+energy[top]+1)
                    scores[top]=fit.max(0)
                if not build:
                    for pos in top:
                        qual=self.quality.get(self.names[ids[pos]])
                        if qual is not None and qual!=key:
                            scores[pos]=-1
                a,b=sorted(top,key=lambda k:-scores[k])[:2]
                name=self.names[ids[a]]
                v,delta=scores[a],scores[a]-scores[b]
                if debug:
                    print('%4.0f %4.0f'%(slots[n][0],slots[n][1]), name, round(float(v),3),
                          round(float(delta),3), self.names[ids[b]], key)
                if v>.81 and delta>.023:
                    found[n]=name
                elif not build:
                    plant=self.crops.identify(view,*slots[n])
                    if plant:
                        found[n]=plant

        return [(round(slots[n][0]), round(slots[n][1]), found[n]) for n in sorted(found)]

    def recognize(self,view,debug=False):
        mode=detect_mode(view)
        if mode=='-':
            return '-', []
        slots=bag(view) if mode=='B' else construction(view,mode)[1]
        return mode, self.match(view,mode,slots,debug)


def thumbnails(view,slots,mode):
    # Compare the same part of each icon regardless of row or column.
    # The cache stores only small crops in RAM, without labels or quantity.
    edge=44 if mode=='B' else 58
    out=np.empty((len(slots),12,12,3),np.uint8)
    for i,(x,y,_) in enumerate(slots):
        if int(x)==x and int(y)==y:
            left,top=int(x)-edge//2,int(y)-edge//2
            tile=view[top:top+edge,left:left+edge]
        else:
            tile=cv2.getRectSubPix(view,(edge,edge),(x-.5,y-.5))
        cv2.resize(tile,(12,12),dst=out[i],interpolation=cv2.INTER_AREA)
    out[:,:3,:3]=0
    out[:,9:,7:]=0
    out[:,9:,:3]=0
    return out.reshape(len(slots),-1).astype(np.float32)


class Tracker:
    """Fit the grid on every frame. Never extrapolate a name across a page switch."""
    def __init__(self, engine, collection=None):
        self.engine=engine
        self.collection=collection
        self.reset()

    def reset(self):
        if self.collection:
            self.collection.reset()
            if self.collection.flowers:
                self.collection.flowers.reset_view()
        self.mode='-'
        self.width=0
        self.samples=None
        self.columns=np.empty(0)
        self.names=[]
        self.last_seen=np.empty(0,dtype=np.int64)
        self.exact_names=[]
        self.frame=0
        self.misses=0
        self.previous=[]
        self.exact=None
        self.fingerprints_cache={}

    def fingerprints(self,view,slots,mode):
        # At half-pixel centres, a 59x59 box covers every contributing
        # sample. Bytes keys check equality even if their hashes collide.
        # Cache at most two expanded grids, never screenshots on disk.
        if mode!='E' or abs(view.shape[1]-1280)>2 or any(
                x%1!=.5 or y%1!=.5 for x,y,_ in slots):
            return thumbnails(view,slots,mode)
        cache=self.fingerprints_cache
        result=np.empty((len(slots),432),np.float32)
        missing=[]
        keys=[]
        for i,(x,y,_) in enumerate(slots):
            key=np.ascontiguousarray(view[int(y)-29:int(y)+30,int(x)-29:int(x)+30]).tobytes()
            prev=cache.get(key)
            if prev is None:
                missing.append(i)
                keys.append(key)
            else:
                result[i]=prev
        if missing:
            fresh=thumbnails(view,[slots[i] for i in missing],mode)
            result[missing]=fresh
            for key,fingerprint in zip(keys,fresh):
                if len(cache)>=112:
                    cache.pop(next(iter(cache)))
                cache[key]=fingerprint.copy()
        return result

    def track(self,view,mode,extra=0):
        if mode!=self.mode or self.width!=view.shape[1]:
            self.reset()
            self.mode=mode
            self.width=view.shape[1]
        self.frame+=1
        if mode=='-':
            return []
        slots=bag(view,extra) if mode=='B' else construction(view,mode)[1]
        if not slots:
            self.previous=[]
            self.exact=None
            return []
        tiny=self.fingerprints(view,slots,mode)
        if self.exact is not None and np.array_equal(tiny,self.exact):
            self.last_seen[self.last_seen==self.frame-1]=self.frame
            return self.stabilize([(int(x+.5),int(y+.5),name)
                                   for (x,y,_),name in zip(slots,self.exact_names) if name])
        answers=[None]*len(slots)
        if self.samples is not None:
            # A nearest match in pixel space handles motion in either direction,
            # including jumps of one or more whole cells between frames.
            distance,index=cv2.batchDistance(tiny,self.samples,cv2.CV_32F,
                                            normType=cv2.NORM_L1,K=1)
            limit=tiny.shape[1]*5.0
            for n in np.flatnonzero(distance[:,0]<=limit):
                k=index[n,0]
                age=self.frame-self.last_seen[k]
                # Small changes can be an entirely different bud colour
                # or seed emblem. Never infer these from a similar thumbnail.
                if distance[n,0] and self.names[k].endswith(('种子','苞')):
                    continue
                if self.names[k] and age<120:
                    answers[n]=self.names[k]
                    self.last_seen[k]=self.frame
                elif not self.names[k] and age<4:
                    answers[n]=''
            # Some desktops include our previous row of text in the new
            # frame. Ignore only the band actually painted by that label.
            if mode=='E' and self.previous:
                # The entire list scrolls together. Remove the previous label
                # stripe from both sides of a batched comparison, including
                # coloured buds, hover highlights and search results.
                stripe=(self.previous[0][1]-slots[0][1])%PITCH-PITCH/2
                centers=(np.arange(12)+.5)*58/12-29
                # Include a two-pixel alignment margin so the visible part
                # of a bud can still be required to match exactly.
                keep=abs(centers-stripe)>13
                uncertain=np.flatnonzero([a is None for a in answers])
                if len(uncertain) and not keep.all():
                    saved=self.samples.reshape(len(self.names),12,-1)[:,keep].reshape(len(self.names),-1)
                    # In a vertical scroll an obscured bud cannot have
                    # changed columns. Allow two pixels of fit error.
                    xs=np.array([slots[n][0] for n in uncertain])
                    columns=(np.abs(xs[:,None]-self.columns)<2).astype(np.uint8)
                    for off in (0,-1,1,-2,2):
                        if not len(uncertain):
                            break
                        if off==0:
                            tests=tiny[uncertain]
                        else:
                            tests=thumbnails(view,[(slots[n][0],slots[n][1]+off,None) for n in uncertain],mode)
                        tests=tests.reshape(len(tests),12,-1)[:,keep].reshape(len(tests),-1)
                        dist,nearest=cv2.batchDistance(tests,saved,cv2.CV_32F,normType=cv2.NORM_L1,K=1,mask=columns)
                        for i in np.flatnonzero(dist[:,0]<4.6*tests.shape[1]):
                            k=nearest[i,0]
                            if self.names[k].endswith('苞') and dist[i,0]>0:
                                continue
                            if self.names[k] and self.frame-self.last_seen[k]<120:
                                answers[uncertain[i]]=self.names[k]
                                self.last_seen[k]=self.frame
                        pending=np.array([answers[n] is None for n in uncertain])
                        uncertain,columns=uncertain[pending],columns[pending]
            if mode=='B' and self.previous:
                shift=34.2
                side=44
                old=np.asarray([(a,b-shift) for a,b,_ in self.previous])
                centers=(np.arange(12)+.5)*side/12-side/2
                uncertain=np.flatnonzero(distance[:,0]>limit)
                for n in uncertain:
                    x,y,_=slots[n]
                    near_x=old[abs(old[:,0]-x)<16,1]-y
                    if not len(near_x):
                        continue
                    dy=near_x[np.argmin(abs(near_x))]
                    if abs(dy)>side*.5+12:
                        continue
                    # Only mask a bar when its dark background is present.
                    cut=view[round(y+dy)-6:round(y+dy)+6,round(x)-14:round(x)+14]
                    if cv2.countNonZero(near(cut,np.array([43,47,43]),18))<45:
                        continue
                    keep=abs(centers-dy)>10
                    if keep.sum()<6:
                        continue
                    saved=self.samples.reshape(len(self.names),12,-1)[:,keep].reshape(len(self.names),-1)
                    # Rounding at the exposed tile edge may bias the fit when
                    # the last label overlaps it. Verify alternate alignments.
                    alternatives=[(x,y+off,None) for off in (-3,-2,-1,0,1,2,3)]
                    test=thumbnails(view,alternatives,mode).reshape(7,12,-1)[:,keep].reshape(7,-1)
                    dist,nearest=cv2.batchDistance(test,saved,cv2.CV_32F,normType=cv2.NORM_L1,K=1)
                    best=int(dist.argmin())
                    k=nearest[best,0]
                    if (dist[best,0]<5.8*test.shape[1] and self.names[k] and
                            not self.names[k].endswith(('种子','苞')) and self.frame-self.last_seen[k]<120):
                        answers[n]=self.names[k]
                        self.last_seen[k]=self.frame
        new=[i for i,a in enumerate(answers) if a is None]
        self.misses+=len(new)
        if new:
            result=self.engine.match(view,mode,[slots[i] for i in new])
            by_position={(x,y):name for x,y,name in result}
            for i in new:
                x,y,_=slots[i]
                answers[i]=by_position.get((round(x),round(y)),'')
            if self.samples is None:
                self.samples=tiny[new]
                self.last_seen=np.full(len(new),self.frame,dtype=np.int64)
            else:
                self.samples=np.vstack((self.samples,tiny[new]))
                self.last_seen=np.append(self.last_seen,np.full(len(new),self.frame))
            self.columns=np.append(self.columns,[slots[i][0] for i in new])
            self.names.extend(answers[i] for i in new)
            if len(self.names)>200:
                keep=np.argsort(self.last_seen)[-160:]
                self.columns=self.columns[keep]
                self.samples=self.samples[keep]
                self.names=[self.names[i] for i in keep]
                self.last_seen=self.last_seen[keep]
        labels=[(int(x+.5),int(y+.5),name) for (x,y,_),name in zip(slots,answers) if name]
        # Reuse only the names for identical thumbnails. Coordinates still
        # come from this frame, including sub-tile scrolls.
        self.exact=tiny if len(labels)==len(slots) else None
        self.exact_names=answers
        return self.stabilize(labels)

    def stabilize(self,labels):
        # Suppress single-pixel fit noise, but don't smooth or delay a scroll.
        # A slow drag accumulates against the last displayed coordinate.
        if len(labels)==len(self.previous) and labels:
            by_cell=lambda tag:(tag[2],tag[0],tag[1])
            if all(name==text and abs(x-a)<=1 and abs(y-b)<=1
                   for (x,y,name),(a,b,text) in zip(sorted(labels,key=by_cell),
                                                     sorted(self.previous,key=by_cell))):
                return self.previous
        self.previous=labels
        return labels

    def handle(self,view,current,extra=0):
        if current=='N':
            return self.collection.garden.cards(view,self.collection.known) if self.collection else '-'
        # At idle only the right toolbar and a small dialogue region are read.
        if current in ('-','G') and self.collection and self.collection.known:
            areas=shop_areas(view)
            if areas or current=='G':
                self.reset()
                return self.collection.shop(areas)
            if self.collection.garden.selected(view) and any(n.endswith('种子') for n in self.collection.known):
                self.reset()
                return 'N'
        if extra:
            mode='B' if tall_bag(view,extra) else '-'
        else:
            mode=detect_mode(view,current)
        if current!=mode or mode=='-':
            self.reset()
            return mode
        labels=self.track(view,mode,extra)
        if self.collection:
            self.collection.observe(view,mode,labels)
        def decorate(name):
            color=self.engine.flowers.colors.get(name)
            return f'#{color}:{name}' if color else name
        return '|'.join([mode]+[f'{x},{y},{decorate(name)}' for x,y,name in labels])


def serve():
    """Read one mode-specific region per request. The first is a toolbar probe."""
    import struct
    root=Path(sys.executable).resolve().parents[1]
    engine=Matcher(root)
    offline='--offline' in sys.argv
    path=None if offline else Path(os.environ['LOCALAPPDATA'])/'PetitLabels'/'collection.json'
    seed=json.loads(os.environ.get('LABELS_FIXTURE','{}')) if offline else None
    inventory=Collection(root,path,seed)
    tracker=Tracker(engine,inventory)
    # Send only health flags and aggregate counts, and only on change.
    size=-1
    seeds=0
    dark=0
    def health():
        nonlocal size,seeds
        if size!=len(inventory.known):
            size=len(inventory.known)
            seeds=sum(n.endswith('种子') for n in inventory.known)
        flags=(int(inventory.unsaved) | (int(inventory.ocr.failed)<<1) |
               (int(inventory.ocr.net is not None)<<2) | (int(dark>=3)<<3))
        return flags,size,seeds

    sent=health()
    count_icons=len(engine.names)+len(engine.flowers.plant_names)+len(engine.seeds.names)
    print('READY5',count_icons,*sent,flush=True)
    pipe=sys.stdin.buffer
    view=None
    last_result='-'
    extra=0

    def reply(line,prior_time):
        nonlocal sent
        # Mark completed stable reads only. The host may reuse their result
        # before the next inventory poll if all pixels still match.
        sampled=(tracker.exact is not None and inventory.sample_time>prior_time and
                 not (inventory.flowers and inventory.flowers.rechecking))
        state=health()
        prefix='' if state==sent else '@%d %d %d '%state
        sent=state
        extra_stock=inventory.flowers.take() if inventory.flowers else ''
        print(prefix+('=' if sampled else '')+line+extra_stock,flush=True)

    while header:=pipe.read(8):
        w,code=struct.unpack('<ii',header)
        prior_time=inventory.sample_time
        if w==0 and code in (3,4):
            inventory.flowers=FlowerScan(engine.flowers) if code==3 else None
            inventory.reset()
            if code==3:
                print('FLOWERS '+','.join(f'{k}:{v}' for k,v in SWATCHES.items()),flush=True)
            else:
                print('OFF',flush=True)
            continue
        if offline and (w,code)==(0,1):
            print(json.dumps(inventory.known,ensure_ascii=False,sort_keys=True),flush=True)
            continue
        if (w,code)==(0,2) and view is not None and tracker.mode in ('S','E','B'):
            # The host compared the whole viewport while downsampling.
            # Retry uncertain cells normally; an empty result is never pinned.
            if tracker.exact is None:
                last_result=tracker.handle(view,tracker.mode,extra)
            else:
                inventory.observe(view,tracker.mode,tracker.previous)
            reply(last_result,prior_time)
            continue
        if (w,code)==(0,0):
            inventory.clear()
            tracker.reset()
            sent=health()
            print('CLEARED',*sent,flush=True)
            continue
        adaptive=code==ord('+')
        mode='-' if adaptive else chr(code)
        extra=0
        if mode in ('P','b'):
            # The host sends height instead of width for this pair. P only
            # carries the rightmost strip. Never look for a shop in it.
            if not 720<w<=1050:
                raise ValueError('unexpected bag height')
            extra,w=w-720,1280
            mode='-' if mode=='P' else 'B'
            width,y=(112,110) if mode=='-' else VIEWPORTS['B']
        else:
            if not 880<=w<=3840 or mode not in VIEWPORTS:
                raise ValueError('unexpected viewport')
            width,y=VIEWPORTS[mode]
            width=width or w
        bottom=700+extra
        grid=4*width*(bottom-y)
        count=grid+(4*574*175 if not extra and mode in ('-','G') else 0)
        raw=pipe.read(count)
        if len(raw)!=count:
            break
        if view is None or view.shape[:2]!=(bottom,w):
            view=np.zeros((bottom,w,3),np.uint8)
        if grid:
            pixels=np.frombuffer(raw,np.uint8,count=grid).reshape(bottom-y,width,4)
            cv2.cvtColor(pixels,cv2.COLOR_BGRA2BGR,dst=view[y:,w-width:])
        if count>grid:
            dialogue=np.frombuffer(raw,np.uint8,offset=grid).reshape(175,574,4)
            cv2.cvtColor(dialogue,cv2.COLOR_BGRA2BGR,dst=view[480:655,w//2-287:w//2+287])
        # Sample only the regions already captured for the idle probe.
        if (mode=='-' and view[116:700:12,-280::12].max()<12 and
                view[480:655:12,w//2-287:w//2+287:12].max()<12):
            dark=min(dark+1,3)
        else:
            dark=0
        # A tall probe has no centre strip and cannot verify a dialogue.
        if extra and mode=='-':
            tracker.reset()
            last_result='B' if tall_bag(view,extra) else '-'
        else:
            last_result=tracker.handle(view,mode,extra)
        if adaptive:
            if last_result=='B' and not bag_column(view):
                last_result='-'
            elif last_result in ('S','E'):
                y=560 if last_result=='S' else 270
                if not (build_controls(view,w,y,True) or build_controls(view,w,y-43,True)):
                    last_result='-'
        reply(last_result,prior_time)


if __name__=='__main__':
    if sys.argv[1:]==['--prepare-index']:
        build_index(ROOT)
    else:
        serve()
