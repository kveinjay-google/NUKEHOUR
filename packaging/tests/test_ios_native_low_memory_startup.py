"""Guard the native launch path, which runs before Game.InitializeRuntime."""
from pathlib import Path
import unittest
ROOT = Path(__file__).resolve().parents[2]

class NativeLowMemoryStartupTest(unittest.TestCase):
    def test_native_startup_contract_runs_before_each_build(self):
        source = (ROOT / 'ios/OpenRA.iOS/OpenRA.iOS.csproj').read_text()
        self.assertIn('-p test_ios_native_low_memory_startup.py', source)

    def test_native_preferences_do_not_initialize_engine_paths(self):
        # These native views execute before Game.Initialize receives the bundle
        # path. Either property freezes EngineDir and breaks that later override.
        for file in ['IosImporterArtwork.cs', 'IosNativeLanguage.cs']:
            source = (ROOT / 'ios/OpenRA.iOS' / file).read_text()
            self.assertNotIn('Platform.SupportDir', source, file)
            self.assertNotIn('Platform.EngineDir', source, file)

    def test_launcher_follows_device_language(self):
        source = (ROOT / 'ios/OpenRA.iOS/IosNativeLanguage.cs').read_text()
        self.assertIn('LanguageSelectionPolicy.Resolve(LanguageSelectionPolicy.SystemPreference, systemLanguageTag)', source)
        help_source = (ROOT / 'ios/OpenRA.iOS/IosContentWizardView.Help.cs').read_text()
        self.assertIn('完整文件夹或 ZIP', help_source)
        self.assertIn('complete folder or a ZIP archive', help_source)

    def test_policy_exists_before_native_views(self):
        source = (ROOT / 'ios/OpenRA.iOS/AppDelegate.cs').read_text()
        physical = source.index('IosMemoryPolicy.PhysicalMemoryBytes =')
        start = source.index('IosMemoryPolicy.StartSession(true, IosMemoryMode.Automatic);')
        self.assertLess(physical, start)
        self.assertLess(start, source.index('new ViewController(nativeStrings)'))

    def test_native_art_downsamples_during_decode(self):
        path = ROOT / 'ios/OpenRA.iOS/IosNativeArtwork.cs'
        self.assertTrue(path.exists(), 'Native art must have a bounded decode path')
        source = path.read_text()
        self.assertIn('IosMemoryPolicy.Current.LowMemory', source)
        self.assertIn('CreateThumbnailFromImageAlways = true', source)
        self.assertIn('MaxPixelSize = 1024', source)
        self.assertIn('ShouldCache = false', source)
        self.assertNotIn('UIGraphics.BeginImageContext', source)

    def test_both_native_art_entry_points_use_bounded_decoder(self):
        for file in ['ViewController.cs', 'IosImporterArt.cs']:
            source = (ROOT / 'ios/OpenRA.iOS' / file).read_text()
            self.assertIn('IosNativeArtwork.Load(', source, file)
            self.assertNotIn('UIImage.FromFile(', source, file)

if __name__ == '__main__': unittest.main()
