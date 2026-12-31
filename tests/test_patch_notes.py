"""The public CUCKOO changelog uses these entries after the manifest advances."""
import datetime
import json
from pathlib import Path
import re
import unittest

ROOT = Path(__file__).resolve().parents[1]


class PatchNotesTests(unittest.TestCase):
    def test_release_notes(self):
        source = (ROOT / 'CEX.cs').read_text(encoding='utf-8-sig')
        current = re.search(r'CurrentVersion\s*=\s*new Version\("([0-9.]+)"\)', source)[1]
        notes = json.loads((ROOT / 'patch-notes.json').read_text(encoding='utf-8'))
        self.assertEqual(notes[0]['version'], current, 'Write Korean patch notes for the new version')
        versions = []
        for note in notes:
            self.assertRegex(note['version'], r'^[0-9]+\.[0-9]+\.[0-9]+$')
            versions.append(tuple(map(int, note['version'].split('.'))))
            self.assertEqual(datetime.date.fromisoformat(note['date']).isoformat(), note['date'])
            self.assertRegex(note['title'], '[가-힣]')
            self.assertTrue(note['changes'])
            for category, title, detail in note['changes']:
                self.assertIn(category, ['신규', '개선', '수정'])
                self.assertRegex(title, '[가-힣]')
                self.assertRegex(detail, '[가-힣]')
        self.assertEqual(versions, sorted(set(versions), reverse=True))
