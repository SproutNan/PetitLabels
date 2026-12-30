"""Opt-in scan tests. Uses the portable interpreter and its local atlases only."""
import sys
import unittest
from pathlib import Path

import cv2
import numpy as np

sys.path.insert(0,str(Path(__file__).resolve().parent))
from collection_view import Collection, FlowerScan, Flowers
import recognizer as r

ROOT=Path(sys.executable).resolve().parents[1]
SHOTS=[]


class FlowerScanTests(unittest.TestCase):
    def setUp(self):
        self.memory=Collection(ROOT)
        self.scan=FlowerScan(Flowers(ROOT/'resource/data'))
        self.memory.flowers=self.scan
        self.view=np.zeros((700,1280,3),np.uint8)
        self.memory.counts.bag=self.memory.counts.build=lambda v,x,y:int(v[y+20,x+20,0]) or None
        self.tick=0

    def read(self,items,mode='E',offset=0,repeats=3,tab=None,step=.15):
        labels=[]
        self.view.fill(0)
        if tab is not None:
            self.view[285:291,778:818]=(96,213,251)
            cv2.circle(self.view,(tab,331),24,(96,228,251),-1)
        for i,(name,qty) in enumerate(items):
            x,y=70+i*87+offset,405
            labels.append((x,y,name))
            self.view[y+20,x+20]=qty
        for _ in range(repeats):
            self.tick+=step
            self.memory.observe(self.view,mode,labels,now=self.tick)

    def test_separate_sources_and_stack_updates(self):
        items=[('粉月季',8),('粉月季株',3),('粉月季花苞',4),('粉月季种子',15),
               ('粉月季盆栽',23),('菠萝种子',60),('丰硕茄子株',17)]
        self.read(items,'B')
        self.assertEqual(self.scan.counts,{'粉月季种子':15})
        self.read(items)
        self.assertEqual(self.scan.counts,{'粉月季株':3,'粉月季花苞':4,'粉月季种子':15})
        self.assertTrue(self.scan.take())
        self.read(items,'S')
        self.assertFalse(self.scan.take())
        self.read([('粉月季株',2)])
        self.read([('粉月季株',1)],repeats=1)
        self.assertEqual(self.scan.counts['粉月季株'],2)
        self.read([('粉月季株',1)])
        self.assertEqual(self.scan.counts['粉月季株'],1)
        self.read([('粉月季株',99),('粉月季株',7)])
        self.assertEqual(self.scan.counts['粉月季株'],106)
        self.memory.clear()
        self.assertFalse(self.scan.counts)
        self.assertEqual(self.scan.take(),'\t')

    def test_closing_gap_and_offscreen(self):
        a,b,c,d=('白百合株',10),('青百合花苞',1),('黄百合株',3),('红帝王花株',2)
        self.read([a,b,c,d])
        self.read([b,c,d])
        self.assertEqual(self.scan.counts[a[0]],10)
        self.read([a,b,c,d])
        self.read([a,c,d])
        self.assertEqual(self.scan.counts[b[0]],0)
        self.assertEqual(self.memory.known[b[0]],1)
        self.read([a,b,c,d])
        self.assertEqual(self.scan.counts[b[0]],1)

    def test_gap_after_placement_and_unreadable_neighbours(self):
        a,b,c=('杉树',20),('青百合花苞',1),('竹子',7)
        self.read([a,b,c])
        # Placing an item can hide the toolbar and reset the tracker.
        r.Tracker(None,self.memory).reset()
        self.read([('杉树',0),('竹子',0)],offset=2)
        self.assertEqual(self.scan.counts[b[0]],0)
        self.assertEqual(self.memory.known[b[0]],1)
        self.assertIn(b[0]+':0',self.scan.take())
        self.read([a,b,c])
        self.assertEqual(self.scan.counts[b[0]],1)

    def test_last_stack_pending_and_recovery(self):
        a,b=('白百合株',5),('青百合花苞',1)
        self.read([a,b])
        self.scan.take()
        self.read([a],repeats=2)
        self.assertFalse(self.scan.take())  # one stable sample is insufficient
        self.read([a],repeats=1)
        self.assertIn(b[0]+':-1',self.scan.take())
        self.assertEqual(self.memory.known[b[0]],1)
        self.read([a,b])
        self.assertIn(b[0]+':1',self.scan.take())
        self.read([a,(b[0],0)],repeats=1)
        self.assertEqual(self.scan.counts[b[0]],1)
        self.read([a,(b[0],0)],repeats=1)
        self.assertEqual(self.scan.counts[b[0]],-1)
        self.read([a,(b[0],4)])
        self.assertEqual(self.scan.counts[b[0]],4)

    def test_scroll_and_category_are_not_depletion(self):
        a,b,c=('白百合株',1),('青百合花苞',1),('黄百合株',2)
        self.read([a,b,c],'S')
        self.read([b,c],'S')
        self.assertEqual(self.scan.counts,dict([a,b,c]))
        self.read([a,b,c])
        self.read([a,b],offset=14)
        self.assertEqual(self.scan.counts,dict([a,b,c]))
        self.read([a,b,c],tab=55)
        self.read([a,c],tab=264)
        self.assertEqual(self.scan.counts,dict([a,b,c]))
        self.read([],tab=55)
        self.assertEqual(self.scan.counts,dict([a,b,c]))
        self.read([a,b,c],tab=264)
        self.read([b,c],tab=264)
        self.assertEqual(self.scan.counts[a[0]],-1)  # horizontal change on vertical list

    def test_lone_stack(self):
        a=('黄百合株',2)
        self.read([a],tab=264)
        self.read([],tab=264,repeats=1)
        self.assertEqual(self.scan.counts[a[0]],2)
        self.read([],tab=264)
        self.assertEqual(self.scan.counts[a[0]],-1)
        self.read([a],tab=264)
        self.assertEqual(self.scan.counts[a[0]],2)
        self.memory.clear()
        self.read([],tab=264)
        self.assertFalse(self.scan.counts)

    def test_last_pair_rechecked_quickly(self):
        a,b=('白百合株',10),('青百合花苞',3)
        self.read([a,b])
        self.read([a,(b[0],2)],repeats=1)
        self.assertEqual(self.scan.counts[b[0]],3)
        self.assertTrue(self.scan.rechecking)
        self.read([a,(b[0],2)],repeats=1,step=.06)
        self.assertEqual(self.scan.counts[b[0]],2)
        self.assertFalse(self.scan.rechecking)
        self.read([a],step=.06)
        self.assertEqual(self.scan.counts[b[0]],-1)

    def test_motion_does_not_write_shop(self):
        for offset in (10,16,20,28,40):
            self.read([('白冰凌花苞',3),('白冰凌花株',6)],'S',offset,1)
        self.assertEqual(self.scan.counts,{'白冰凌花苞':3,'白冰凌花株':6})
        self.assertFalse(self.memory.known)

    def test_real_scroll(self):
        if not SHOTS:
            self.skipTest('pass compact flowers, expanded plants and seed bag images')
        from test_scroll import frames
        r.ROOT=ROOT
        r.INDEX=ROOT/'icon-index-v1.npz'
        engine=r.Matcher(ROOT)
        for path,mode in zip(SHOTS,'SEB'):
            src=cv2.resize(cv2.imdecode(np.fromfile(path,np.uint8),1),(1280,720),interpolation=cv2.INTER_AREA)
            memory=Collection(ROOT)
            tracker=r.Tracker(engine,memory)
            memory.flowers=FlowerScan(engine.flowers)
            for i in range(4):
                memory.observe(src,mode,tracker.track(src,mode),now=i+1)
            expected=memory.flowers.counts.copy()
            self.assertTrue(expected)
            memory.clear()
            for k,delta in enumerate([1,4,9,15,24,36,51,69,87,95,80,54,43,31,22,7,1,0]):
                current=frames(src,mode,delta)
                memory.observe(current,mode,tracker.track(current,mode),now=10+k*.1)
                for name,q in memory.flowers.counts.items():
                    if name in expected:
                        self.assertEqual(q,expected[name],(mode,name,delta))
            print(mode,'motion',len(memory.flowers.counts),'stationary',len(expected))
            self.assertGreaterEqual(len(memory.flowers.counts),len(expected)//2)
            if mode!='B':
                # Slow scrolls may pause at the clipping edge of a cell.
                # Make every stack a last one and settle at every pixel.
                memory.clear()
                memory.counts.build=lambda *args:1
                tick=20
                for delta in [*range(23),*range(22,-22,-1),0,87,0]:
                    current=frames(src,mode,delta)
                    for _ in range(3):
                        tick+=.15
                        memory.observe(current,mode,tracker.track(current,mode),now=tick)
                    self.assertEqual(set(memory.flowers.counts.values()),{1},(mode,delta))


if __name__=='__main__':
    if len(sys.argv)==4:
        SHOTS.extend(sys.argv[1:])
        del sys.argv[1:]
    unittest.main()
