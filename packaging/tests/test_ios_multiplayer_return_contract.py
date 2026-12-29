"""Build gate for the two Build 143 return-to-browser crash paths."""
from pathlib import Path
import unittest

ROOT = Path(__file__).resolve().parents[2]

class IosMultiplayerReturnContract(unittest.TestCase):
    def test_lobby_exit_preserves_browser_mode(self):
        text = (ROOT / 'engine/OpenRA.Mods.Common/Widgets/Logic/MultiplayerLogic.cs').read_text()
        callback = text.split('void OnLobbyExit()', 1)[1].split('DiscordService.UpdateStatus', 1)[0]
        self.assertIn('"MULTIPLAYER_PANEL"', callback)
        self.assertIn('{ "initialMode", serverListLogic.Mode }', callback)
        # Disconnect restores the base ModData after a room Mod switch. The new
        # browser must capture that live runtime, not the retiring Mod runtime.
        self.assertLess(callback.index('Game.Disconnect();'), callback.index('Ui.OpenWindow('))

    def test_optional_arguments_are_completed_before_aot_dispatch(self):
        text = (ROOT / 'engine/OpenRA.Game/ObjectCreator.cs').read_text()
        method = text.split('public object CreateUsingArgs(', 1)[1].split('return ctor.Invoke(a);', 1)[0]
        self.assertLess(method.index('CompleteOptionalArguments(ctor, args)'), method.index('GeneratedAotObjectRegistry.TryCreateWithArgs'))

if __name__ == '__main__':
    unittest.main()
