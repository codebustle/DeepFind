"""Portable source-contract checks; Windows interaction tests remain mandatory."""
import unittest
from pathlib import Path
from xml.etree import ElementTree as ET

ROOT = Path(__file__).resolve().parents[1]
APP = ROOT / 'src/DeepFind.App'
NS = {'w': 'http://schemas.microsoft.com/winfx/2006/xaml/presentation'}
NAME = '{http://schemas.microsoft.com/winfx/2006/xaml}Name'
KEY = '{http://schemas.microsoft.com/winfx/2006/xaml}Key'
ID = 'AutomationProperties.AutomationId'


class RectificationContract(unittest.TestCase):
    def test_native_combo_template(self):
        styles = ET.parse(APP / 'Styles/SoftWindows.xaml').getroot()
        self.assertFalse(any(s.get(KEY) == 'SoftComboBox' or s.get('TargetType') == 'ComboBox' for s in styles),
                         'A custom explicit or implicit style masks the Fluent theme template')
        window = ET.parse(APP / 'MainWindow.xaml').getroot()
        for combo in window.iterfind('.//w:ComboBox', NS):
            self.assertNotIn('Style', combo.attrib, 'Use native Fluent implicit theme')

    def test_main_commands_and_stable_paging(self):
        window = ET.parse(APP / 'MainWindow.xaml').getroot()
        toolbar = next((e for e in window.iter() if e.get(NAME) == 'HeaderToolbar'), None)
        self.assertIsNotNone(toolbar, 'Expected responsive top toolbar')
        ids = {e.get(ID) for e in toolbar.iter()}
        self.assertTrue({'IndexSettingsButton', 'ThemeToggle'} <= ids)
        for label in ('ResultCount', 'PageLabel'):
            elem = next(e for e in window.iter() if e.get(ID) == label)
            self.assertTrue(elem.get('Width'), f'{label} needs a reserved layout width')
        pager = next((e for e in window.iter() if e.get(NAME) == 'PageNavigation'), None)
        self.assertIsNotNone(pager, 'Keep previous/next buttons and page label together at minimum width')
        self.assertTrue({'FirstPage', 'PreviousPage', 'PageLabel', 'NextPage', 'LastPage'} <= {e.get(ID) for e in pager.iter()})

    def test_no_scheduled_source_reconciliation(self):
        vm = (APP / 'MainViewModel.cs').read_text(encoding='utf-8-sig')
        self.assertNotIn('DispatcherTimer', vm)
        self.assertNotIn('FileSystemWatcher', vm)
        self.assertIn('HasStartedScan()', vm)

    def test_settings_no_theme_or_intervals_and_brand(self):
        settings = ET.parse(APP / 'IndexWindow.xaml').getroot()
        names = {e.get(NAME) for e in settings.iter()}
        self.assertFalse({'ThemeChoice', 'LocalHours', 'NetworkHours'} & names)
        self.assertTrue(any('Developed by Codebustle' in (e.get('Text') or '') for e in settings.iter()))


if __name__ == '__main__':
    unittest.main()
