#!/usr/bin/env python3
"""Refresh the reviewed NUKE HOUR resources in the iOS PublicClean manifest.

The allowlist is deliberately explicit.  This script does not scan or approve
new files, and it preserves the existing provenance classification for every
previously reviewed resource.
"""

from __future__ import annotations

import hashlib
import json
from pathlib import Path


ROOT = Path(__file__).resolve().parents[1]
MANIFEST = ROOT / "packaging" / "ios" / "public_clean_manifest.json"

REVIEWED_EXISTING = (
    "mods/ra2/chrome/confirmation-dialogs.yaml",
    "mods/ra2/chrome/gamesave-browser.yaml",
    "mods/ra2/chrome/gamesave-loading.yaml",
    "mods/ra2/chrome/settings-ai.yaml",
    "mods/ra2/rules/trees.yaml",
    "mods/ra2-content/chrome-images.yaml",
    "mods/ra2-content/content.yaml",
    "mods/ra2/chrome/connection.yaml",
    "mods/ra2/chrome/lobby.yaml",
    "mods/ra2/chrome/ranked.yaml",
    "mods/ra2/chrome/map-chooser.yaml",
    "mods/ra2/chrome/multiplayer-browser.yaml",
    "mods/ra2/chrome/multiplayer-createserver.yaml",
    "mods/ra2/chrome/multiplayer-directconnect.yaml",
    "mods/ra2/chrome/ingame-observer.yaml",
    "mods/ra2/audio/notifications.yaml",
    "mods/ra2/chrome/mainmenu.yaml",
    "mods/ra2/chrome.yaml",
    "mods/ra2/chrome/settings-advanced.yaml",
    "mods/ra2/chrome/settings-display.yaml",
    "mods/ra2/chrome/settings.yaml",
    "mods/ra2/fluent/chrome.ftl",
    "mods/ra2/fluent/mod.ftl",
    "mods/ra2/fluent/zh-CN/chrome.ftl",
    "mods/ra2/fluent/zh-CN/mod.ftl",
    "mods/ra2/mod.yaml",
    "mods/ra2/fluent/rules.ftl",
    "mods/ra2/fluent/zh-CN/rules.ftl",
    "mods/ra2/rules/world.yaml",
    "mods/ra2/rules/ai-profiles.yaml",
    "mods/ra2/rules/ai.yaml",
    "mods/ra2/weapons/explosions.yaml",
    "mods/ra2/weapons/melee.yaml",
    "mods/ra2/weapons/misc.yaml",
    "mods/ra2/weapons/zaps.yaml",
    "mods/ra2/rules/tech-structures.yaml",
    "mods/ra2/rules/allied-structures.yaml",
    "mods/ra2/rules/defaults.yaml",
    "mods/ra2/rules/player.yaml",
    "mods/ra2/rules/soviet-structures.yaml",
    "mods/ra2/rules/yuri-infantry.yaml",
    "mods/ra2/rules/yuri-structures.yaml",
    "mods/ra2/uibits/commandbar-icons-remastered.png",
    "mods/ra2/uibits/ios-commandbar-glyphs-allies-v4.png",
    "mods/ra2/uibits/ios-commandbar-glyphs-soviets-v4.png",
    "mods/ra2/uibits/ios-commandbar-glyphs-yuri-v4.png",
)

NEW_PROJECT_ORIGINAL = (
    "mods/ra2/uibits/soviet-console.png",
    "mods/ra2/uibits/soviet-matte.png",
    "mods/ra2/uibits/match-options-satin.png",
    "mods/ra2/uibits/cc-save-browser-headings.png",
    "mods/ra2/uibits/cc-save-progress-heading.png",
    "mods/ra2/uibits/save-archive-actions.png",
    "mods/ra2/uibits/settings-approved-controls.png",
    "mods/ra2/uibits/settings-approved-controls@2x.png",
    "mods/ra2/uibits/settings-approved-soviet-sealed.png",
    "mods/ra2/uibits/settings-approved-allied-sealed.png",
    "mods/ra2/weapons/resource-destruction.yaml",
    'mods/ra2/uibits/lobby-posters/tactical-account-season-v1.png',
    'mods/ra2/uibits/lobby-posters/ranked-debrief-bunker-v1.png',
    'mods/ra2/uibits/lobby-posters/tactical-hub-icons-v1.png',
    'mods/ra2/uibits/lobby-posters/connection-step-icons-v1.png',
    'mods/ra2/uibits/lobby-posters/tactical-harbor.png',
    'mods/ra2/uibits/lobby-posters/tactical-rounded-controls.png',
    'mods/ra2/uibits/lobby-posters/tactical-hub-scenes.png',
    'mods/ra2/uibits/lobby-posters/allies.png',
    'mods/ra2/uibits/lobby-posters/soviet.png',
    'mods/ra2/uibits/lobby-posters/yuri.png',
    'mods/ra2/uibits/lobby-posters/metal-controls.png',
    "mods/ra2/sequences/production-cameos-soviet-hd-v2.yaml",
    'mods/ra2/uibits/production-cameos-soviet-hd-v2/schp-hd-en.png',
    'mods/ra2/uibits/production-cameos-soviet-hd-v2/schp-wide-en.png',
    'mods/ra2/uibits/production-cameos-soviet-hd-v2/naindp-hd-en.png',
    'mods/ra2/uibits/production-cameos-soviet-hd-v2/naindp-wide-en.png',

    "mods/ra2/uibits/production-cameos-soviet-hd-v2/schp-hd.png",
    "mods/ra2/uibits/production-cameos-soviet-hd-v2/schp-wide.png",
    "mods/ra2/uibits/production-cameos-soviet-hd-v2/naindp-hd.png",
    "mods/ra2/uibits/production-cameos-soviet-hd-v2/naindp-wide.png",
    "mods/ra2/production-cameo-restoration.tsv",
    "mods/ra2/uibits/replay-covers-v1.png",
    "mods/ra2/uibits/superweapons-v1/iron.png",
    "mods/ra2/uibits/superweapons-v1/psychic.png",
    "mods/ra2/uibits/superweapons-v1/chrono.png",
    "mods/ra2/uibits/superweapons-v1/genetic.png",
    "mods/ra2/uibits/superweapons-v1/lightning.png",
    "mods/ra2/uibits/superweapons-v1/nuke.png",
    "mods/ra2/media/ios-home-background.mp4",
    "mods/ra2/uibits/observer-panel.png",
    "mods/ra2/uibits/observer-panel-2x.png",
    "mods/ra2/uibits/cc-campaign-archive-v2.png",
    "mods/ra2/uibits/commandbar-soviet-panel.png",
    "mods/ra2/uibits/commandbar-soviet-buttons.png",
    "mods/ra2/uibits/commandbar-soviet-icons.png",
    "mods/ra2/uibits/commandbar-soviet-toggle.png",
    "mods/ra2/uibits/cc-special-thanks-hall-ios-pad.png",
    "mods/ra2/uibits/cc-special-thanks-hall-ios-phone.png",
    "mods/ra2/uibits/cc-special-thanks-hall.png",
    "mods/ra2/uibits/cc-soviet-thanks-icon.png",
    "mods/ra2/uibits/cc-soviet-thanks-zh.png",
    "mods/ra2/uibits/cc-soviet-thanks-en.png",
    "mods/ra2/uibits/thanks-desktop-v3.png",
    "mods/ra2/uibits/thanks-phone-v3.png",
    "mods/ra2/uibits/thanks-tablet-v3.png",
    "mods/ra2/chrome/playerprofile.yaml",
    "mods/ra2/chrome/settings-audio.yaml",
    "mods/ra2/chrome/settings-display.yaml",
    "mods/ra2/chrome/settings-hotkeys.yaml",
    "mods/ra2/chrome/settings-input.yaml",
)

BUNDLE_SOURCE_MAPPINGS = {
    "mods/ra2/sequences/production-cameos-large.yaml":
        "packaging/ios/public-resources/sequences/production-cameos-large.yaml",
    "mods/ra2/sequences/production-cameos-hd.yaml":
        "packaging/ios/public-resources/sequences/production-cameos-hd.yaml",
    "mods/common/chrome/mainmenu-prompts.yaml":
        "engine/mods/common/chrome/mainmenu-prompts.yaml",
    "mods/common/fluent/zh-CN/common.ftl":
        "engine/mods/common/fluent/zh-CN/common.ftl",
    "mods/ra2/sequences/civilians.yaml":
        "mods/ra2/sequences/civilians.yaml",
}

SOURCE_EVIDENCE = (
    "mods/ra2/uibits/map-browser/provenance.json",
    "engine/OpenRA.Mods.Common/Widgets/Logic/IntroductionPromptLogic.cs",
    "engine/mods/common/chrome/mainmenu-prompts.yaml",
)


def digest(relative: str) -> tuple[str, int]:
    data = (ROOT / relative).read_bytes()
    return hashlib.sha256(data).hexdigest(), len(data)


def main() -> int:
    payload = json.loads(MANIFEST.read_text(encoding="utf-8"))
    entries = {entry["path"]: entry for entry in payload["files"]}

    for relative in REVIEWED_EXISTING:
        if relative not in entries:
            raise RuntimeError(f"Reviewed manifest entry is missing: {relative}")
        sha256, size = digest(relative)
        entries[relative]["sha256"] = sha256
        entries[relative]["size"] = size

    for relative in NEW_PROJECT_ORIGINAL:
        sha256, size = digest(relative)
        entries[relative] = {
            "path": relative,
            "sha256": sha256,
            "size": size,
            "category": "project-original",
            "license": "GPL-3.0-only / NUKE HOUR project",
            "public": True,
        }

    for bundle_path, source_path in BUNDLE_SOURCE_MAPPINGS.items():
        if bundle_path not in entries:
            raise RuntimeError(f"Reviewed manifest entry is missing: {bundle_path}")
        sha256, size = digest(source_path)
        entries[bundle_path]["sha256"] = sha256
        entries[bundle_path]["size"] = size

    for relative in SOURCE_EVIDENCE:
        if relative not in entries:
            raise RuntimeError(f"Source evidence entry is missing: {relative}")
        sha256, size = digest(relative)
        entries[relative]["sha256"] = sha256
        entries[relative]["size"] = size
        entries[relative]["bundle"] = False

    payload["files"] = sorted(entries.values(), key=lambda entry: entry["path"])
    MANIFEST.write_text(
        json.dumps(payload, ensure_ascii=False, indent=2) + "\n",
        encoding="utf-8",
    )
    print(
        f"Refreshed {len(REVIEWED_EXISTING)} reviewed entries and registered "
        f"{len(NEW_PROJECT_ORIGINAL)} project-original entries, refreshed "
        f"{len(BUNDLE_SOURCE_MAPPINGS)} bundle mappings, and marked "
        f"{len(SOURCE_EVIDENCE)} source-evidence entries outside the bundle"
    )
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
