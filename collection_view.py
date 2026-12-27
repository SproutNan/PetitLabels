"""Offline collection and flower recognition. SPDX-License-Identifier: AGPL-3.0-only
The swatches, bag glyphs and flower feature/digit methods are derived from
MaaPetit client/src/utils/flowerHybrid.ts, agent/next/l2/backpack.py and
agent/flower_vision.py. No game interaction or background scanning.
"""
import json
import os
from pathlib import Path
import time
import zipfile

import cv2
import numpy as np

# Only the atlas's two plant stages get swatches. Never infer them from
# colour words in a generic food, picked flower, planter or furniture name.
SWATCHES = {
    '紫罗兰': '8458c9',
    '堇紫': '5a3f9c',
    '奶桃': 'f7b6a8',
    '奶黄': 'f7e7a8',
    '嫣夜': '504282',
    '嫣紫': 'a855c9',
    '嫣红': 'd63e78',
    '宝蓝': '4c96e6',
    '寒霜': 'dceeff',
    '摇蓝': '4c96e6',
    '星什': '2f3d73',
    '星漫': '7aa7f5',
    '朝颜': 'a873ce',
    '浅粉': 'f49a96',
    '浅紫': 'd9c2ee',
    '浅蓝': '88c9f9',
    '淡粉': 'f8bdd0',
    '淡蓝': '88c9f9',
    '灿黄': 'f4b728',
    '炽橙': 'f27830',
    '炽金': 'e89d22',
    '炽霞': 'e86652',
    '玉金': 'b4c964',
    '瑰茶': 'a84d3a',
    '紫霞': 'a478c4',
    '绮霞': 'e86652',
    '绯粉': 'e35d8a',
    '蓝白': '7cb5f2',
    '雀黄': 'f7df65',
    '雾绒': '2b2633',
    '霞粉': 'f07fa4',
    '青夏': '9ad85c',
    '香槟': 'ead2a8',
    '鹅黄': 'f4e684',
    '黑绒': '2b2633',
    '橘': 'ee8833',
    '橙': 'ee8833',
    '白': 'f4f6f9',
    '粉': 'f398b8',
    '紫': '8458c9',
    '红': 'dc4545',
    '绿': '4aa865',
    '蓝': '4b8be8',
    '青': '3cb8a8',
    '黄': 'f5d24e',
}
GLYPHS = {
    "0": "ccccccccdcc988acceda31129dfc505505cfa13ab22bf905bc30ae805bc40ae914bb31afb317704cfd811119efdc9669dffdeeeeefffeffffffff",
    "1": "ccccddcccccca9cdcdc85239ddab52019dd9ca9319dcaddb419dc9cdb419dc9cdb419dcccdb419ddacdb529ddacdc99bddccdddddddeccccccdef",
    "2": "789bcccccaa878bcdda63215bdba767318dacbcc717dcdddb628ddcdb725cdddb625adddb50269bdd9201337cdb88888adddddddddeeccccccdef",
    "3": "accccccccccbaabddcc73225addb655307dccbcc716dbddb733addcca4139deddcb824cfc9ab813bea423216dfc85457cefddccddeffcccefffff",
    "4": "bbcdccddcbccca9cddccc922bddcca401adddb6332bddc93752bdda448529de7124204ae9655315becccc63aefdddda9cefccddddeffcccefffff",
    "5": "78abbbbaaaa88889bcc810115bcc803779ddc80489bddc812216cddb898219ecccdc508ec979711aec721106cfcb9779cefcddddefffcccefffff",
    "6": "b7788abaaa8bba9bcc8a95349ceba3368bdfc616abdefb325449dfa214404cfa229a21beb428922bfc822216dfcc9667cefbddddefffcefffffff",
    "7": "dddddcddddaaaaaacec633324bec877404cfddcd717dfdcdc32befccd915dffcdc529effcda24cfffdd617dfffdd97cefffdeedeffffeffffffff",
    "8": "cccccccccdc9768cdcc910106ceb506602bec615714cfca20107dfb624524bfb22ac518eb3067208ec711105cfdca879dffcceeeffffcefffffff",
    "9": "ccccccccdccb9abdddc93114adeb305405cea12aa22aea217600aec601201aedc97614cfdcb9418efc94216cffda669cfffddddeffffeffffffff",
}
GLYPH = [np.array([int(v,16) for v in t],np.float32).reshape(13,9) for t in GLYPHS.values()]
BASE = np.array([75,83,90],np.float32)


def _features(crops):
    f = crops[:,3:26,4:28].astype(np.float32) - BASE
    f += 1.2*(f-f.mean(axis=-1,keepdims=True))
    return f.reshape(len(f),-1)


class BudPalette:
    """Find the parts that change colour among buds of the same species."""
    def __init__(self,ids,tiles):
        self.ids=ids
        family=tiles[ids].astype(np.float32)
        # Similar stems and leaves have little variance. Weight the most
        # distinctive pixels and keep the number and label bands out.
        weight=family.var(axis=0).max(axis=2)
        weight[:3]=0
        weight[22:]=0
        y,x=np.where(weight>weight.max()*.14)
        w=weight[y,x]
        self.scale=(w/np.linalg.norm(w))[:,None]
        bank=(family[:,y,x]*self.scale).reshape(len(ids),-1)
        self.bank=bank.T.copy()
        self.energy=np.square(bank).sum(1)
        # Test all integer displacements within four pixels in one pass.
        dy,dx=np.mgrid[-4:5,-4:5].reshape(2,81,1)
        self.samples={}
        for side in (55,69):
            yy=(4.5+(y+.5)*side/32+dy).astype(np.float32)
            xx=(4.5+(x+.5)*side/32+dx).astype(np.float32)
            self.samples[side]=cv2.convertMaps(xx,yy,cv2.CV_16SC2)

    def match(self,view,slot,build):
        x,y,bg=slot
        side=69 if build else 55
        # Keep the native pixels here. Interpolate only once at the
        # subpixel positions of the high-variance parts of the bud.
        tile=cv2.getRectSubPix(view,(side+10,side+10),(int(x),int(y)))
        if not build or not np.array_equal(bg,BASE):
            tint=bg.astype(float)
            tile[cv2.inRange(tile,tint-14,tint+14)!=0]=BASE
        blurred=cv2.GaussianBlur(tile,(5,5),.45 if build else .35)
        samples=cv2.remap(blurred,*self.samples[side],cv2.INTER_LINEAR)
        f=(samples*self.scale).reshape(len(samples),-1)
        squared=np.square(f).sum(1)[:,None]+self.energy-2*(f@self.bank)
        errors=np.sqrt(np.maximum(0,squared.min(0)))
        a,b=errors.argsort()[:2]
        if errors[a]<=40 and errors[b]-errors[a]>=4:
            return self.ids[a]
        return None


class Flowers:
    def __init__(self,data):
        with np.load(data/'flower_inventory.npz',allow_pickle=False) as atlas:
            self.names=[]
            self.colors={}
            families={}
            for name in atlas['names'].tolist():
                prefix=next((p for p in SWATCHES if name.startswith(p)),'')
                color=SWATCHES.get(prefix)
                species=name[len(prefix):] or name
                families.setdefault(species,[]).append(len(self.names))
                for stage in (('苞' if name.endswith('冰凌花') else '花苞'),'株'):
                    self.names.append(name+stage)
                    if color:
                        self.colors[name+stage]=color
            self.tiles=atlas['icons']
            self.buds={}
            for group in families.values():
                if len(group)>1:
                    palette=BudPalette(group,self.tiles)
                    self.buds.update(dict.fromkeys(group,palette))
            f=_features(self.tiles)
            self.bank=f.T.copy()
            self.energy=np.square(f).sum(1)

    def load_plants(self,pack):
        # Keep the full-resolution flower atlas for conservative retries.
        # The small bank checks nine alignments for all new cells in one pass.
        names=list(self.names)
        tiles=list(self.tiles)
        if pack.is_file():
            with np.load(pack,allow_pickle=False) as plants:
                tree=plants['icons'].astype(np.float32)
                alpha=tree[:,:,:,3:]/255
                blended=tree[:,:,:,:3]*alpha+BASE*(1-alpha)
                tiles.extend(blended.astype(np.uint8))
                names.extend(plants['names'].tolist())
        self.plant_names=names
        yy,xx=np.mgrid[:24,:24]
        keep=(yy>=3)&(yy<20)&(xx>=3)&(xx<21)
        y,x=np.where(keep)
        self.offsets=np.array([((y+j)*26+x+i) for j in range(3) for i in range(3)])
        refs=np.stack([cv2.resize(t,(24,24),interpolation=cv2.INTER_AREA)[keep] for t in tiles])
        bank=self.colored(refs)
        self.pictures=bank.T.copy()
        self.norm=np.square(bank).sum(1)

    @staticmethod
    def colored(samples):
        b,g,r=cv2.split(samples.astype(np.float32)-BASE)
        mid=(b+g+r)*.4
        return cv2.merge((b*2.2-mid,g*2.2-mid,r*2.2-mid)).reshape(len(samples),-1)

    def plants(self,view,slots,build):
        if not slots:
            return {}
        side=75 if build else 60
        small=np.empty((len(slots),26,26,3),np.uint8)
        for i,(x,y,bg) in enumerate(slots):
            patch=cv2.getRectSubPix(view,(side,side),(x-.5,y-.5))
            if not build or abs(int(bg[0])-75)>8:
                tint=bg.astype(float)
                patch[cv2.inRange(patch,tint-14,tint+14)!=0]=BASE
            cv2.resize(patch,(26,26),dst=small[i],interpolation=cv2.INTER_AREA)
        patches=small.reshape(len(slots),-1,3)[:,self.offsets].reshape(len(slots)*9,-1,3)
        f=self.colored(patches)
        scores=2*(f@self.pictures)/(np.square(f).sum(1)[:,None]+self.norm)
        scores=scores.reshape(len(slots),9,-1).max(1)
        top=np.argpartition(-scores,1,axis=1)[:,:2]
        result={}
        for i,(a,b) in enumerate(top):
            value=scores[i,a]
            if value>=.74 and a in self.buds:
                # The whole silhouette selects the species. Only resolve a
                # colour if its bud pattern and overall shape both agree.
                bud=self.buds[a].match(view,slots[i],build)
                if bud is not None and scores[i,bud]>=.71:
                    result[i]=self.names[bud],max(.9,scores[i,bud])
            elif value>=.87 and value-scores[i,b]>.014:
                result[i]=self.plant_names[a],value
            elif value>=.74 and a<len(self.names):
                flower=self.identify(view,*slots[i],build)
                if flower:
                    result[i]=flower,.9
        return result

    def identify(self,view,x,y,bg,build):
        # Test the full coloured flower silhouette. Ignore lower-right counts.
        side=69 if build else 55
        tile=cv2.getRectSubPix(view,(side+10,side+10),(x-.5,y-.5))
        if not build or not np.array_equal(bg,BASE):
            # Only strip the flat slot background. Leave actual petals untouched.
            tile[np.max(np.abs(tile.astype(np.float32)-bg),axis=2)<14]=BASE
        step=2 if build else 1
        crops=[cv2.resize(tile[j:j+side,i:i+side],(32,32),interpolation=cv2.INTER_AREA)
               for j in range(1,10,step) for i in range(1,10,step)]
        f=_features(np.stack(crops))
        scores=(2*(f@self.bank)/(np.square(f).sum(1)[:,None]+self.energy)).max(0)
        a,b=np.argsort(-scores)[:2]
        if scores[a]>=.89 and scores[a]-scores[b]>=.012:
            return self.names[a]
        return None


def _mask(image,low,high):
    return cv2.inRange(image,np.array(low,np.uint8),np.array(high,np.uint8))


def _boxes(mask):
    return sorted((tuple(cv2.boundingRect(c)) for c in cv2.findContours(
        mask,cv2.RETR_EXTERNAL,cv2.CHAIN_APPROX_SIMPLE)[0]),key=lambda rect:rect[0])


class Quantities:
    def __init__(self,data,ocr):
        self.ocr=ocr
        with np.load(data/'flower_ui.npz',allow_pickle=False) as ui:
            self.digits=ui['digits'].astype(np.int16)
            self.codes=ui['labels']

    def build(self,view,x,y):
        roi=view[y+15:y+33,x-6:x+33]
        mask=_mask(roi,(126,143,149),(186,206,215))
        boxes=[b for b in _boxes(mask) if 9<=b[3]<=15 and b[1]>=1]
        if not boxes or not 26<=boxes[-1][0]+boxes[-1][2]/2<=32:
            return None
        # Read the contiguous, right-aligned glyphs. A light trunk or pot
        # can otherwise be mistaken for a preceding digit.
        first=len(boxes)-1
        while first>0:
            left,top,w,h=boxes[first-1]
            if not (8<=boxes[first][0]-left<=12 and abs(boxes[-1][1]-top)<=1):
                break
            first-=1
        value=0
        for left,top,w,h in boxes[first:]:
            digit=cv2.resize(roi[top:top+h,left:left+w,1],(8,12),interpolation=cv2.INTER_AREA)
            errors=np.abs(self.digits-digit).mean(axis=(1,2))
            best=errors.argmin()
            code=int(self.codes[best])
            if errors[best]>28 or errors[self.codes!=code].min()-errors[best]<2:
                return None
            value=value*10+code
        return value or None

    def bag(self,view,x,y):
        # Only dark digits surrounded by a pale stroke qualify. A stack of one
        # has no glyph in the bag. If there is an ambiguous mark, skip it.
        roi=view[y+7:y+27,x+7:x+30]
        qty=self._bag_digits(roi)
        if qty is None and view.shape[0]>720:
            # Small native-height captures can have fragmented outlines.
            # Retry only unresolved glyphs using the same digit safeguards.
            qty=self._bag_digits(cv2.GaussianBlur(roi,(3,3),.45))
        return qty

    def _bag_digits(self,roi):
        mask=_mask(roi,(33,45,60),(106,120,140))
        parts=_boxes(mask)
        parts=[(l,t,w,h) for l,t,w,h in parts if l>=2 and 2<=t<=9 and 3<=w<=8 and 7<=h<=11]
        gray=cv2.cvtColor(roi,cv2.COLOR_BGR2GRAY).astype(np.float32)
        if not parts or parts[-1][0]<8:
            if max(cv2.matchTemplate(gray,g,cv2.TM_CCOEFF_NORMED).max() for g in GLYPH)<.68:
                return 1
            return None
        l,t,w,h=parts[-1]
        if not 11<=l+w/2<=18:
            return None
        pair=len(parts)>=2 and 6<=l-parts[-2][0]<=10 and abs(t-parts[-2][1])<=1
        if pair:
            l0,t0,w0,h0=parts[-2]
            if l0+w0/2>10 or l+w/2<13:
                return None
        else:
            # A lone digit sits closer to the centre. In the units column of
            # a pair a broken tens glyph must never turn 24 into 4.
            if l+w/2>=15:
                return None
            l0=l
        if t+h>=19 or (gray[t+h:t+h+2,l0:l+w]>175).mean()<.45:
            return None
        # Narrow pairs can be 11 or 17 after scaling. Read both glyphs.
        patch=roi[t-2:t+h+2,max(0,l0-2):l+w+2]
        text=self.ocr.read(patch)
        if not text and pair:
            # A dark envelope edge sometimes enters the two-pixel border.
            # Preserve both glyphs, reducing only the padding on a retry.
            text=self.ocr.read(roi[t-1:t+h+1,l0-1:l+w+1])
        if text.isdecimal() and len(text)==(2 if pair else 1) and not text.startswith('0'):
            return int(text)
        return None


class CropPlants:
    """Secondary lookup for unrecognised live plants, never seed counts."""
    def __init__(self,pack):
        self.pack=pack
        self.refs=None

    def identify(self,view,x,y,bg):
        if self.refs is None:
            if self.pack is None:
                return None
            try:
                with np.load(self.pack,allow_pickle=False) as atlas:
                    self.names=atlas['names'].tolist()
                    icons=atlas['icons'].astype(np.float32)
            except (OSError,ValueError,KeyError,EOFError,zipfile.BadZipFile):
                self.pack=None
                return None
            if len(self.names)<2 or icons.shape!=(len(self.names),48,48,4):
                self.pack=None
                return None
            alpha=icons[:,:,:,3:]/255
            rgb=icons[:,:,:,:3]*alpha+BASE*(1-alpha)
            self.refs=np.stack([self.core(t) for t in rgb.astype(np.uint8)])
        # Use the plant silhouette and fruit together, excluding the label,
        # lower right quantity and colour of the rarity disc.
        tint=bg.astype(float)
        patch=cv2.getRectSubPix(view,(60,60),(x-.5,y-.5))
        patch[cv2.inRange(patch,tint-14,tint+14)!=0]=BASE
        tests=np.stack([self.core(patch[i:i+54,j:j+54])
                        for i in (2,3,4) for j in (2,3,4)])
        distances,ids=cv2.batchDistance(tests,self.refs,cv2.CV_32F,normType=cv2.NORM_L1,K=2)
        errors=np.full(len(self.names),np.inf)
        np.minimum.at(errors,ids,distances/self.refs.shape[1])
        a,b=errors.argsort()[:2]
        if errors[a]<12 and errors[b]-errors[a]>4:
            return self.names[a]
        return None

    @staticmethod
    def core(tile):
        sample=cv2.resize(tile,(26,26),interpolation=cv2.INTER_AREA)[3:23,4:22]
        sample[16:,12:]=0
        return sample.flatten()


class Seeds:
    """Read the emblem independently of the nearly identical bag or envelope."""
    def __init__(self,pack):
        self.names=[]
        if not pack.is_file():
            return
        with np.load(pack,allow_pickle=False) as atlas:
            self.names=atlas['names'].tolist()
            icons=atlas['icons'].astype(np.float32)
        alpha=icons[:,:,:,3:]/255
        tiles=(icons[:,:,:,:3]*alpha+np.float32([196,202,203])*(1-alpha)).astype(np.uint8)
        self.refs=np.stack([cv2.resize(t,(54,54)) for t in tiles])
        self.emblems=self.refs[:,19:39,17:37].reshape(len(tiles),-1).copy()

    def identify(self,view,slots):
        if not self.names:
            return {}
        cells=[i for i,(_,_,bg) in enumerate(slots) if bg[1]>185 and bg[0]>165]
        if not cells:
            return {}
        tiles=[]
        for n in cells:
            x,y,_=slots[n]
            tiles.append(view[int(y)-30:int(y)+30,int(x)-30:int(x)+30])
        tiles=np.stack(tiles)
        # Search +/- 3 px for the badge. The count and the previous label
        # must not influence either the identity or the runner-up margin.
        tests=np.stack([tiles[:,19+j:39+j,17+i:37+i] for j in range(7) for i in range(7)],axis=1)
        width=self.emblems.shape[1]
        distance,index=cv2.batchDistance(tests.reshape(-1,width),self.emblems,cv2.CV_32F,
                                       normType=cv2.NORM_L1,K=2)
        found={}
        for n,(errors,ids) in enumerate(zip(distance.reshape(len(cells),-1),index.reshape(len(cells),-1))):
            best=errors.argmin()
            choice=ids[best]
            if errors[best]>18*width or errors[ids!=choice].min()-errors[best]<3*width:
                continue
            j,i=divmod(int(best)//2,7)
            # Reject unrelated items even if a small part resembles the badge.
            actual=tiles[n,j+7:j+38,i+7:i+47]
            if cv2.absdiff(actual,self.refs[choice,7:38,7:47]).mean()<28:
                found[cells[n]]=self.names[choice]
        return found


class LocalOCR:
    """Single-line, on-demand CPU OCR, using only MaaPetit's existing recognition model."""
    def __init__(self,root):
        self.root=root
        self.net=None
        self.failed=False

    def read(self,patch):
        if self.failed or not patch.size:
            return ''
        try:
            if self.net is None:
                os.environ['MAAPETIT_ORT_DML']='0'
                from maapetit.agent.ort_ctypes import create_ort_session
                folder=self.root/'resource/model/ocr'
                self.keys=['']+(folder/'keys.txt').read_text('utf8').splitlines()+[' ']
                self.net=create_ort_session((folder/'rec.onnx').read_bytes(),
                    dll_path=self.root/'maafw/onnxruntime_maa.dll',intra_op_threads=2)
                if self.net is None:
                    self.failed=True
                    return ''
            width=max(24,round(48*patch.shape[1]/patch.shape[0]))
            image=cv2.resize(patch,(width,48),interpolation=cv2.INTER_CUBIC)
            data=np.ascontiguousarray((image.astype(np.float32)/127.5-1).transpose(2,0,1)[None])
            scores=self.net.run(data,record=False)[0]
            if scores.shape[1]!=len(self.keys):
                return ''
            ids=scores.argmax(1)
            chars=[]
            for i,k in enumerate(ids):
                if k and (not i or k!=ids[i-1]):
                    if scores[i,k]<.93:
                        return ''
                    chars.append(self.keys[k])
            return ''.join(chars).strip()
        except (ImportError,OSError,RuntimeError,ValueError):
            self.failed=True
            return ''


def shop_areas(view):
    # Geometry relative to the centre of the purchase dialogue, normalized
    # to a height of 720. Inspect an NPC badge, a name and a separate price.
    c=view.shape[1]//2
    badge=view[489:522,c-280:c-195]
    if cv2.countNonZero(_mask(badge,(99,164,199),(161,220,248)))<1470:
        return None
    paper=view[570:649,c-264:c+233]
    if cv2.countNonZero(_mask(paper,(190,215,216),(236,253,255)))<paper.shape[0]*paper.shape[1]*.60:
        return None
    cyan=_mask(paper,(159,146,40),(214,205,126))
    x,y,w,h=cv2.boundingRect(cyan[:36])
    if w<24 or h<13 or h>28 or x+w>490 or cv2.countNonZero(cyan[38:76,:220])<48:
        return None
    left=c-264+x
    top=570+y
    return (view[493:520,c-263:c-213],view[top-3:top+h+3,left-3:left+w+3],left+w//2,top-18)


class GardenShop:
    """Glen's gardening grid. Only the bag can supply quantities."""
    def __init__(self,ocr):
        self.ocr=ocr
        self.tab_key=None
        self.active=False
        self.titles={}

    @staticmethod
    def selected(view):
        # The right end of the active underline fits into the idle probe.
        bar=view[116:122,-269:-205]
        gap=view[116:122,-191:-148]
        ivory=lambda patch: cv2.countNonZero(_mask(patch,(192,227,235),(243,255,255)))
        return ivory(bar)>310 and ivory(gap)<100

    def cards(self,view,known):
        if not known or not self.selected(view):
            return '-'
        tab=view[81:109,-321:-234]
        key=tab.tobytes()
        if self.tab_key!=key:
            self.tab_key=key
            self.active=self.ocr.read(tab)=='缤纷园艺'
        if not self.active:
            return '-'
        result=['N']
        for offset in (613,451,289,128):
            x=view.shape[1]-offset
            # An available card has a light nameplate above a dark price
            # band. Locate that edge afresh, even in mid-scroll. Dimmed
            # sold-out cards fail the light test. Never OCR the price.
            side=view[130:700,x+53:x+57,2].mean(axis=1)
            edges=np.flatnonzero((side[:-2]>210)&(side[1:-1]>=150)&(side[2:]<150))+132
            for y in edges:
                if y<182 or y>692 or side[y-130:y-124].mean()>102:
                    continue
                patch=view[y-23:y-2,x-58:x+58]
                if patch[:,:5,2].mean()<210 or patch[:,-5:,2].mean()<210:
                    continue
                ink=_mask(patch,(15,30,35),(145,155,165))
                l,t,w,h=cv2.boundingRect(ink)
                if not (38<=w<=110 and 10<=h<=17 and abs(l+w/2-58)<4):
                    continue
                title=patch[:,max(0,l-5):l+w+5]
                key=title.tobytes()
                if key not in self.titles:
                    if len(self.titles)>=96:
                        self.titles.pop(next(iter(self.titles)))
                    self.titles[key]=self.ocr.read(title)
                name=self.titles[key]
                count=known.get(name)
                if name.endswith('种子') and count and count>0:
                    result.append(f'{x},{y-36},【已拥有：{count}】')
        return '|'.join(result)


class Collection:
    """Last confirmed positive observations. A scan is never a complete inventory."""
    def __init__(self,root,filename=None,seed=None):
        self.path=filename
        self.ocr=LocalOCR(root)
        self.garden=GardenShop(self.ocr)
        self.counts=Quantities(root/'resource/data',self.ocr)
        self.known={}
        self.shop_key=None
        self.offer=''
        self.unsaved=False
        self.reset()
        if filename and filename.is_file():
            try:
                doc=json.loads(filename.read_text('utf8'))
                if isinstance(doc,dict) and doc.get('version')==1:
                    seed=doc.get('items')
            except (OSError,ValueError):
                self.unsaved=True
        if isinstance(seed,dict):
            self.known={n:q for n,q in seed.items() if isinstance(n,str) and type(q) is int and 0<q<10000}

    def reset(self):
        self.previous={}
        self.previous_layout=None
        self.sample_time=0
        self.last_patch={}

    def save(self):
        if self.path is None:
            return
        try:
            self.path.parent.mkdir(parents=True,exist_ok=True)
            temp=self.path.with_suffix('.tmp')
            temp.write_text(json.dumps(dict(version=1,items=self.known),ensure_ascii=False,
                                       sort_keys=True),encoding='utf8')
            os.replace(temp,self.path)
            self.unsaved=False
        except OSError:
            self.unsaved=True

    def clear(self):
        self.reset()
        self.known.clear()
        self.save()

    def observe(self,view,mode,labels,now=None):
        # No number recognition while scrolling. Verify two independent
        # stationary views before updating a count. Never add across frames.
        if mode not in ('B','S','E') or not labels:
            self.reset()
            return
        layout=(mode,tuple(labels))
        if layout!=self.previous_layout:
            self.reset()
            self.previous_layout=layout
            return
        now=time.monotonic() if now is None else now
        if now-self.sample_time<.13:
            return
        self.sample_time=now
        read=self.counts.bag if mode=='B' else self.counts.build
        seen={}
        for x,y,name in labels:
            key=(x,y,name)
            crop=view[y+7:y+33,x-6:x+33]
            cached=self.last_patch.get(key)
            if cached is not None and np.array_equal(cached[0],crop) and cached[2]>=2:
                qty=cached[1]
            else:
                qty=read(view,x,y)
                self.last_patch[key]=(crop.copy(),qty,1 if not cached or qty!=cached[1] else cached[2]+1)
            if qty:
                # Only stacks in the same frame may contribute to a sum.
                seen[name]=seen.get(name,0)+qty
        changed={n:q for n,q in seen.items() if q==self.previous.get(n) and self.known.get(n)!=q}
        self.previous=seen
        if changed:
            self.known.update(changed)
            self.save()

    def shop(self,areas):
        if areas is None or not self.known:
            return '-'
        npc,title,x,y=areas
        key=(npc.tobytes(),title.tobytes())
        if key!=self.shop_key:
            self.shop_key=key
            self.offer=self.ocr.read(title) if self.ocr.read(npc)=='格连' else ''
        count=self.known.get(self.offer)
        if count and self.offer:
            return f'G|{x},{y},【已拥有：{count}】'
        return 'G'
