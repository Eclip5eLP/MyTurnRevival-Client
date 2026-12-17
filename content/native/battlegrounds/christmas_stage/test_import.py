"""The import copies boards of our own into the project and gives each one bundle. Run: python -I <this file>"""
import importlib.util
import sys
import tempfile
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[4]
sys.path.insert(0, str(ROOT / 'tools'))
spec = importlib.util.spec_from_file_location('native_import', ROOT / 'tools' / 'native_import.py')
native_import = importlib.util.module_from_spec(spec)
spec.loader.exec_module(native_import)


class OwnBoards(unittest.TestCase):
    def test_board_is_copied_and_bundled(self):
        with tempfile.TemporaryDirectory() as tmp:
            native = Path(tmp)
            bundle_map = {}
            native_import.own_boards(native, ROOT / 'content', bundle_map)
            folder = 'Assets/hotres/battleground/battleground_christmasstage'
            assets = bundle_map['assets/hotres/battleground/battleground_christmasstage.bundle']
            self.assertIn(folder + '/Battleground_ChristmasStage.prefab', assets)
            self.assertIn(folder + '/clean.png', assets)
            self.assertIn(folder + '/props.png', assets)
            self.assertFalse([a for a in assets if a.endswith('.meta')])
            for a in assets:
                self.assertTrue((native / a).is_file(), a)
                self.assertTrue((native / (a + '.meta')).is_file(), a)


if __name__ == '__main__':
    unittest.main()
