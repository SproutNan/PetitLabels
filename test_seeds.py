"""Portable tests. Optional: test_seeds.py seed-bag.png garden-shop.png.
SPDX-License-Identifier: AGPL-3.0-only
"""
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest

import cv2
import numpy as np

ROOT=Path(__file__).resolve().parent
sys.path.insert(0,str(ROOT))
from collection_view import GardenShop, Quantities
import recognizer as r

SHOTS=[]


class GardenTests(unittest.TestCase):
    def test_broken_tens_digit_never_yields_units_only(self):
        class Stub:
            def read(self,patch):
                return '4'
        reader=Quantities(ROOT/'resource/data',Stub())
        frame=np.full((70,70,3),230,np.uint8)
        roi=frame[27:47,27:50]
        ink=(50,70,90)
        # Simulate isolated ink fragments where the 2 in 24 should be.
        roi[7:9,6:10]=ink
        roi[12:16,5:11]=ink
        roi[7:16,15:19]=ink
        self.assertIsNone(reader.bag(frame,20,20))
        roi[:]=230
        roi[7:16,11:15]=ink
        self.assertEqual(reader.bag(frame,20,20),4)

    def test_only_confirmed_seeds_on_active_tab(self):
        view=np.zeros((700,1280,3),np.uint8)
        view[116:122,-269:-205]=(217,250,255)
        x=1280-613
        view[200:284,x-64:x+64]=(206,228,231)
        view[265:278,x-28:x+28]=(55,72,94)
        known={'菠萝种子':81,'菠萝':4,'茄子种子':0,'2':2}
        for tab,title,want in [('缤纷园艺','菠萝种子','N|667,248,【已拥有：81】'),
                               ('缤纷园艺','菠萝','N'),('缤纷园艺','茄子种子','N'),
                               ('缤纷园艺','已售罄','N'),('缤纷园艺','2','N'),
                               ('缤纷园艺','玉米种子','N'),('杂货小物','菠萝种子','-')]:
            class Reader:
                def read(self,patch):
                    return tab if len(patch)==28 else title
            shop=GardenShop(Reader())
            self.assertEqual(shop.cards(view,known),want)
        self.assertFalse(GardenShop.selected(np.zeros_like(view)))

    @unittest.skipUnless(sys.platform=='win32','requires Windows renderer')
    def test_bag_to_store_in_portable_host(self):
        if not SHOTS:
            self.skipTest('requires the two development screenshots')
        with tempfile.TemporaryDirectory() as tmp:
            def preview(source,tag,stock):
                image=Path(tmp)/(tag+'.png')
                env=dict(os.environ,LABELS_FIXTURE=json.dumps(stock),LABELS_VERIFY='1')
                subprocess.run([str(ROOT/'物品名浮窗.exe'),'--preview',source,str(image)],
                               env=env,cwd=ROOT,check=True,timeout=30)
                first,second=Path(str(image)+'.txt').read_text('utf-8-sig').splitlines()
                self.assertEqual(first,second,'labels changed on recapturing the overlay')
                return first,json.loads(Path(str(image)+'.json').read_text('utf-8-sig'))

            # An older record must be corrected by the two stable reads.
            labels,stock=preview(SHOTS[0],'bag',{'卷心菜种子':4})
            self.assertEqual(labels.count('|'),32)
            self.assertEqual(len(stock),32)
            crops='小麦 番茄 甜瓜 水稻 土豆 菠萝 卷心菜 辣椒 玉米 草莓 黄瓜 胡萝卜 茄子 大蒜 火龙果 蓝莓'
            self.assertEqual([stock[n+'种子'] for n in crops.split()],
                             [22,34,29,29,24,81,24,12,36,20,24,32,33,44,67,97])
            self.assertEqual(stock['白朱顶红种子'],17)
            self.assertEqual(stock['青百合种子'],14)
            result,after=preview(SHOTS[1],'garden',stock)
            self.assertEqual(after,stock)
            self.assertEqual([p.split(',')[2] for p in result.split('|')[1:]],
                             [f'【已拥有：{q}】' for q in (81,34,36,33,24,29,24,81,33)])

    def test_scroll_and_switch(self):
        if not SHOTS:
            self.skipTest('requires gardening screenshot')
        im=cv2.imdecode(np.fromfile(SHOTS[1],np.uint8),1)
        frame=cv2.resize(im,(round(im.shape[1]*720/im.shape[0]),720),interpolation=cv2.INTER_AREA)
        memory=r.Collection(ROOT,seed={'菠萝':4})
        tracker=r.Tracker(None,memory)
        self.assertEqual(tracker.handle(frame,'-'),'-')
        memory.known.update({'菠萝种子':81,'水稻种子':29,'小麦种子':22,'胡萝卜种子':32})
        self.assertEqual(tracker.handle(frame,'-'),'N')
        for shift in (0,-11,-45,-65,-20,0,17,25):
            moved=frame.copy()
            moved[130:700]=np.roll(moved[130:700],shift,axis=0)
            result=tracker.handle(moved,'N')
            self.assertEqual(result,f'N|{frame.shape[1]-613},{247+shift},【已拥有：81】'
                                    f'|{frame.shape[1]-128},{434+shift},【已拥有：81】')
        memory.known['菠萝种子']=3
        self.assertEqual(tracker.handle(frame,'N').count('【已拥有：3】'),2)
        frame[110:126]=0
        self.assertEqual(tracker.handle(frame,'N'),'-')


if __name__=='__main__':
    if len(sys.argv)==3:
        SHOTS.extend(str(Path(p).resolve()) for p in sys.argv[1:])
        del sys.argv[1:]
    unittest.main()
