"""Offline regression for buds. Optionally supply the six-bud compact strip.
SPDX-License-Identifier: AGPL-3.0-only
"""
import sys
from pathlib import Path
import unittest

import cv2
import numpy as np

ROOT=Path(__file__).resolve().parent
sys.path.insert(0,str(ROOT))
import recognizer as r

STRIP=None
NAMES=['红向日葵花苞','黄向日葵花苞','绿向日葵花苞',
       '紫帝王花花苞','白帝王花花苞','红帝王花花苞']


class BudTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.engine=r.Matcher(ROOT)

    def test_atlas_colours(self):
        flowers=self.engine.flowers
        ids=[i for i,n in enumerate(flowers.names) if n.endswith('苞')]
        self.assertEqual(set(ids),set(flowers.buds))
        for build,side,bg in [(True,69,r.BASE),(False,55,r.DISC[0])]:
            grid=np.full((90*((len(ids)+9)//10),900,3),bg,np.uint8)
            slots=[]
            for n,index in enumerate(ids):
                x,y=n%10*90+45,n//10*90+45
                icon=cv2.resize(flowers.tiles[index],(side,side))
                if not build:
                    icon[r.near(icon,r.BASE,6)!=0]=bg
                x0,y0=x-side//2,y-side//2
                grid[y0:y0+side,x0:x0+side]=icon
                slots.append((x+.5,y+.5,bg))
            for dx,dy in [(0,0),(1,-2),(-.5,1.5)]:
                results=flowers.plants(grid,[(x+dx,y+dy,b) for x,y,b in slots],build)
                self.assertEqual([results.get(i,(None,))[0] for i in range(len(ids))],
                                 [flowers.names[i] for i in ids])

    def test_compact_scroll(self):
        if STRIP is None:
            self.skipTest('requires six-bud compact strip')
        # Reveal each variant after its same-species neighbour has been cached.
        # A cold lookup with all six visible did not reproduce the original bug.
        tracker=r.Tracker(self.engine)
        positions=list(range(1170,555,-11))
        for x in positions+positions[::-1]:
            frame=np.zeros((720,1280,3),np.uint8)
            width=min(1280-x,STRIP.shape[1])
            frame[564:564+len(STRIP),x:x+width]=STRIP[:,:width]
            actual=tracker.track(frame,'S')
            visible=[n for i,n in enumerate(NAMES) if x+40.5+87*i<=1215]
            self.assertEqual([n for _,_,n in actual],visible)
        self.assertEqual([self.engine.flowers.colors[n] for n in NAMES],
                         ['dc4545','f5d24e','4aa865','8458c9','f4f6f9','dc4545'])


if __name__=='__main__':
    if len(sys.argv)==2 and not sys.argv[1].startswith('-'):
        strip=cv2.imdecode(np.fromfile(sys.argv.pop(),np.uint8),cv2.IMREAD_COLOR)
        STRIP=cv2.resize(strip,(515,141),interpolation=cv2.INTER_AREA)
    unittest.main()
