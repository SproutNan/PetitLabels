"""Verify the optional icon index against a packaged standalone directory."""
import sys
import tempfile
import unittest
from pathlib import Path

import numpy as np

ROOT=Path(sys.argv.pop(1)).resolve() if len(sys.argv)>1 else Path(__file__).resolve().parent
sys.path.insert(0,str(ROOT))
import recognizer as r


class IndexTests(unittest.TestCase):
    def test_prepared_features_equal_original(self):
        names,kinds,atlas=r.prepare_icons(ROOT)
        result=r.read_index(ROOT,ROOT/'icon-index-v1.npz')
        self.assertIsNotNone(result)
        self.assertEqual(result[0],names)
        self.assertEqual(result[1],kinds)
        np.testing.assert_array_equal(result[2],atlas)

    def test_missing_corrupt_and_stale(self):
        with tempfile.TemporaryDirectory() as tmp:
            path=Path(tmp)/'fixture.npz'
            self.assertIsNone(r.read_index(ROOT,path))
            path.write_bytes(b'invalid')
            self.assertIsNone(r.read_index(ROOT,path))
            np.savez(path,inputs=['old'])
            self.assertIsNone(r.read_index(ROOT,path))
            np.savez(path,inputs=r.icon_inputs(ROOT),names=['item'],kinds=[0],
                     atlas=np.zeros((1,1,4),np.uint8))
            self.assertIsNone(r.read_index(ROOT,path))


if __name__=='__main__':
    unittest.main()
