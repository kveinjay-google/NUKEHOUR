
## mainmenu.yaml
notification-enemy-defeated = Enemy defeated.
dialog-save-error-title = Save operation failed
label-save-busy = Saving… Please keep the game open.
notification-save-load-failed = This save is damaged or unreadable. The current game has not been closed.
notification-save-restore-failed = The saved battlefield could not be restored completely. Keep the original save and export a log for diagnosis.
notification-save-map-unavailable = The map required by this save is unavailable. Import the original map and try again.
notification-save-write-failed = Could not save this game. Existing saves are safe. Try again or export the log from About.
notification-save-storage-failed = Could not write the save file. Check free space and file permissions. Existing saves are safe.
notification-save-scripted-map-unsupported = Saving scripted maps is currently unavailable. You can continue playing.

button-mapchooser-panel-third-party-maps-tab = Third-Party Maps
button-main-menu-ui-style-classic = Interface Style: Classic
button-main-menu-ui-style-hd = Interface Style: HD
label-ui-style-classic = Classic
label-ui-style-classic-hd = Classic HD
label-ui-style-modern-hd = Modern HD
map-category-all = All maps
map-category-players-2 = 2 players
map-category-players-3-4 = 3–4 players
map-category-players-5-6 = 5–6 players
map-category-players-7plus = 7+ players
map-category-naval = Naval maps
map-category-snow = Snow maps
map-category-temperate = Temperate maps
label-campaign-title = Campaign
button-front-campaign = Campaign
button-front-multiplayer = Multiplayer
button-front-load = Load Game
button-front-replays = Replays
button-front-settings = Options
button-front-content = Resources
button-front-language = 中文
label-front-commander = Commander
label-front-steel = Steel Tide
label-front-fleet = High Seas Fleet
label-front-storm = Storm Front

## ranked.yaml
label-ranked-hub-title = Multiplayer
button-ranked-match = Ranked Match
button-online-rooms = Online Multiplayer
button-local-multiplayer = LAN Multiplayer
button-season-leaderboard = Season Leaderboard
label-ranked-match-title = Ranked Match
label-ranked-username = Username
label-ranked-password = Password
label-ranked-account = Signed in as { $username }
button-ranked-login = Sign In
button-ranked-register = Create Account
button-ranked-queue = Find 1v1 Match
button-ranked-cancel = Cancel Search
button-ranked-accept = Accept Match
button-ranked-decline = Decline
button-ranked-logout = Sign Out
label-ranked-status-signed-out = Sign in or create an account. Username: 3–24 characters; password: 12–128 characters.
label-ranked-status-restoring = Restoring your secure ranked session…
label-ranked-status-binding = Verifying this installation…
label-ranked-status-keygen = Preparing this installation's secure key…
label-ranked-status-ready = Ready for official 1v1 matchmaking.
label-ranked-status-queued = Searching for a compatible opponent…
label-ranked-status-found = Match found. Accept before the timer expires.
label-ranked-status-waiting-opponent = Accepted. Waiting for your opponent…
label-ranked-status-connecting = Official server assigned. Connecting…
label-ranked-heading-cooldown = Match cooldown
label-ranked-status-cooldown = Queue cooldown active. Please wait briefly.
label-ranked-status-error = Ranked is temporarily unavailable.
label-ranked-error-credentials = The username or password was not accepted.
label-ranked-error-service = Ranked service is unavailable. Ordinary multiplayer is unaffected.
label-ranked-recovery-codes = Recovery codes — save these now: { $codes }
label-ranked-leaderboard-title = Season Leaderboard
label-ranked-leaderboard-loading = Loading current season…
label-ranked-leaderboard-empty = Play 10 ranked matches to qualify for the leaderboard.
label-ranked-rank-column = Rank
label-ranked-player-column = Player
label-ranked-rating-column = Rating
label-ranked-record-column = W–L
label-ranked-result-title = Ranked Match Result
label-ranked-result-opponent = Opponent: { $opponent }
label-ranked-result-pending = Result Pending
label-ranked-result-settling = Waiting for the official server to settle this match…
label-ranked-result-win = Victory
label-ranked-result-loss = Defeat
label-ranked-result-rating = Rating: { $before } → { $after } ({ $delta })
label-ranked-result-complete = Rating updated from the official match record.
label-ranked-result-void = Match Voided
label-ranked-result-void-detail = No rating change was applied.
label-ranked-result-sign-in = Sign in again to view your rating change.
label-ranked-result-retrying = Settlement is still pending. Retrying automatically…
button-ranked-result-continue = Continue

## ingame-debug.yaml
label-debug-panel-title = Debug Options
checkbox-debug-panel-elite-build = Elite Units
checkbox-debug-panel-instant-build = Instant Build Speed
checkbox-debug-panel-enable-tech = Build Everything
checkbox-debug-panel-build-anywhere = Build Anywhere
checkbox-debug-panel-unlimited-power = Unlimited Power
checkbox-debug-panel-instant-charge = Instant Charge Time
checkbox-debug-panel-disable-visibility-checks = Disable Visibility Checks
button-debug-panel-give-cash = Give $20,000
button-debug-panel-grow-resources = Grow Resources
button-debug-panel-give-exploration = Clear Shroud
button-debug-panel-reset-exploration = Reset Shroud
label-debug-panel-visualizations-title = Visualizations
checkbox-debug-panel-show-unit-paths = Show Unit Paths
checkbox-debug-panel-show-customterrain-overlay = Show Custom Terrain
checkbox-debug-panel-show-actor-tags = Show Actor Tags
checkbox-debug-panel-show-depth-preview = Show Depth Data
checkbox-debug-panel-show-combatoverlay = Show Combat Geometry
checkbox-debug-panel-show-geometry = Show Render Geometry
checkbox-debug-panel-show-terrain-overlay = Show Terrain Geometry
checkbox-debug-panel-show-screenmap = Show Screen Map

## ingame-observer.yaml
button-observer-widgets-options = Options (Esc)
button-replay-player-pause-tooltip = Pause
button-replay-player-play-tooltip = Play

button-replay-player-slow =
    .tooltip = Slow speed
    .label = 50%

button-replay-player-regular =
    .tooltip = Regular speed
    .label = 100%

button-replay-player-fast =
    .tooltip = Fast speed
    .label = 200%

button-replay-player-maximum =
    .tooltip = Maximum speed
    .label = MAX

label-basic-stats-player-header = Player
label-basic-stats-cash-header = Cash
label-basic-stats-power-header = Power
label-basic-stats-kills-header = Kills
label-basic-stats-deaths-header = Deaths
label-basic-stats-assets-destroyed-header = Destroyed
label-basic-stats-assets-lost-header = Lost
label-basic-stats-experience-header = Score
label-basic-stats-actions-min-header = APM
label-economy-stats-player-header = Player
label-economy-stats-cash-header = Cash
label-economy-stats-income-header = Income
label-economy-stats-assets-header = Assets
label-economy-stats-earned-header = Earned
label-economy-stats-spent-header = Spent
label-economy-stats-harvesters-header = Harvesters
label-production-stats-player-header = Player
label-production-stats-header = Production
label-support-powers-player-header = Player
label-support-powers-header = Support Powers
label-army-player-header = Player
label-army-header = Army
label-combat-stats-player-header = Player
label-combat-stats-assets-destroyed-header = Destroyed
label-combat-stats-assets-lost-header = Lost
label-combat-stats-units-killed-header = U. Killed
label-combat-stats-units-dead-header = U. Lost
label-combat-stats-buildings-killed-header = B. Killed
label-combat-stats-buildings-dead-header = B. Lost
label-combat-stats-army-value-header = Army Value
label-combat-stats-vision-header = Vision

## ingame-player.yaml
supportpowers-support-powers-palette =
    .ready = READY
    .hold = ON HOLD

button-command-bar-production-x5 =
    .short = ×5
    .tooltip = Produce Five
    .tooltipdesc = Toggle five-at-a-time production. While enabled, each tap queues five units or standard buildings. Unique structures still obey their build limit.

button-command-bar-touch-ctrl =
    .short = CTRL
    .tooltip = Ctrl Modifier
    .tooltipdesc = Toggle Ctrl mode. When enabled, number keys overwrite control groups and battlefield commands force-attack.

button-command-bar-attack-move =
    .label = Atk Move
    .tooltip = Attack Move
    .tooltipdesc = Selected units will move to the desired location
    and attack any enemies they encounter en route.
    
    Hold <(Ctrl)> while targeting to order an Assault Move
    that attacks any units or structures encountered en route.
    
    Left-click icon then right-click on target location.

button-command-bar-land =
    .label = Land
    .tooltip = Land helicopter
    .tooltipdesc = Select clear ground for the helicopter to land. An occupied target uses nearby clear ground.

button-command-bar-force-move =
    .label = Force
    .tooltip = Force Move
    .tooltipdesc = Selected units will move to the desired location
     - Default activity for the target is suppressed
     - Vehicles will attempt to crush enemies at the target location
    
    Left-click icon then right-click on target.
    Hold <(Alt)> to activate temporarily while commanding units.

button-command-bar-force-attack =
    .label = Force Atk
    .tooltip = Force Attack
    .tooltipdesc = Selected units will attack the targeted unit or location
    ignoring their default activity for the target.
    
    Left-click icon then right-click on target.
    Hold <(Ctrl)> to activate temporarily while commanding units.

button-command-bar-guard =
    .label = Guard
    .tooltip = Guard
    .tooltipdesc = Selected units will follow the targeted unit.
    
    Left-click icon then right-click on target unit.

button-command-bar-deploy =
    .label = Deploy
    .tooltip = Deploy
    .tooltipdesc = Selected units will perform their default deploy activity
     - MCVs will unpack into a Construction Yard
     - Construction Yards will re-pack into a MCV
     - Transports will unload their passengers
     - Demolition Trucks and MAD Tanks will self-destruct
     - Aircraft will return to base
    
    Acts immediately on selected units.

button-command-bar-scatter =
    .label = Scatter
    .tooltip = Scatter
    .tooltipdesc = Selected units will stop their current activity
    and move to a nearby location.
    
    Acts immediately on selected units.

button-command-bar-form-up =
    .label = Form Up
    .tooltip = Form Up
    .tooltipdesc = Selected mobile units will immediately assemble
    into a compact formation around their current position.

    Acts immediately without requiring a map target.

button-command-bar-stop =
    .label = Stop
    .tooltip = Stop
    .tooltipdesc = Selected units will stop their current activity.
    Selected buildings will reset their rally point.
    
    Acts immediately on selected targets.

button-ios-viewport-action-stop =
    .label = Stop
button-ios-viewport-action-deploy =
    .label = Deploy
button-ios-viewport-action-select-type =
    .label = Type
button-ios-viewport-action-force-attack =
    .label = Force
button-ios-viewport-action-return-base =
    .label = Base

button-command-bar-queue-orders =
    .label = Waypoint
    .tooltip = Waypoint Mode
    .tooltipdesc = Use Waypoint Mode to give multiple linking commands
    to the selected units. Units will execute the commands
    immediately upon receiving them.
    
    Left-click icon then give commands in the game world.
    Hold <(Shift)> to activate temporarily while commanding units.

button-stance-bar-attackanything =
    .label = Attack
    .tooltip = Attack Anything Stance
    .tooltipdesc = Set the selected units to Attack Anything stance:
     - Units will attack enemy units and structures on sight
     - Units will pursue attackers across the battlefield

button-stance-bar-defend =
    .label = Defend
    .tooltip = Defend Stance
    .tooltipdesc = Set the selected units to Defend stance:
     - Units will attack enemy units on sight
     - Units will not move or pursue enemies

button-stance-bar-returnfire =
    .label = Return
    .tooltip = Return Fire Stance
    .tooltipdesc = Set the selected units to Return Fire stance:
     - Units will retaliate against enemies that attack them
     - Units will not move or pursue enemies

button-stance-bar-holdfire =
    .label = Hold
    .tooltip = Hold Fire Stance
    .tooltipdesc = Set the selected units to Hold Fire stance:
     - Units will not fire upon enemies
     - Units will not move or pursue enemies

button-top-buttons-fps-tooltip = Toggle FPS Display
button-top-buttons-debug-tooltip = Debug Menu
button-top-buttons-floating-controls-tooltip = Show/Hide Touch Controls
button-top-buttons-options-tooltip = Options
button-top-buttons-repair-tooltip = Repair (click buildings)
button-top-buttons-auto-repair-tooltip = Auto-Repair
button-top-buttons-power-tooltip = Auto-Repair
button-top-buttons-beacon-tooltip = Place Beacon
button-top-buttons-sell-tooltip = Sell
labelwithtooltip-player-widgets-cash = <0>
labelwithtooltip-player-widgets-power = <0>

productionpalette-sidebar-production-palette =
    .ready = READY
    .hold = ON HOLD

button-production-types-building-tooltip = Buildings
button-production-types-support-tooltip = Support
button-production-types-infantry-tooltip = Infantry
button-production-types-vehicle-tooltip = Vehicles
button-production-types-aircraft-tooltip = Aircraft
button-production-types-naval-tooltip = Naval
button-production-types-scroll-up-tooltip = Scroll up
button-production-types-scroll-down-tooltip = Scroll down
dropdownbutton-hpf-overlay-locomotor = Select Locomotor
dropdownbutton-hpf-overlay-check = Select BlockedByActor

## mainmenu-prerelease-notification.yaml
label-mainmenu-prerelease-notification-prompt-title = NUKE HOUR developer preview
label-mainmenu-prerelease-notification-prompt-text-a = This pre-alpha build of NUKE HOUR is made available
label-mainmenu-prerelease-notification-prompt-text-b = for the community to follow development and as example for modders.
label-mainmenu-prerelease-notification-prompt-text-c = Many features are missing or incomplete, performance has not been
label-mainmenu-prerelease-notification-prompt-text-d = optimized, and balance will not be addressed until a future beta.
button-mainmenu-prerelease-notification-continue = I Understand

## mainmenu.yaml
label-menu-subtitle = NUKE HOUR


## settings.yaml tabs
button-settings-title = GAME SETTINGS
button-settings-tab-display = Display
button-settings-tab-audio = Audio
button-settings-tab-input = Input
button-settings-tab-touch = Touch
button-settings-tab-hotkeys = Keyboard & Mouse
button-settings-tab-hotkeys-short = Keys
button-settings-tab-advanced = Advanced
label-settings-profile-section = COMMANDER PROFILE
label-settings-resource-section = GAME RESOURCES
label-settings-network-section = NETWORK SERVICES
label-settings-diagnostics-section = DIAGNOSTICS
## settings-advanced.yaml
label-forum-account-section-header = Forum Account

## ingame-player.yaml selection bar
button-selection-bar-group-01 =
    .label = 1
button-selection-bar-group-02 =
    .label = 2
button-selection-bar-group-03 =
    .label = 3
button-selection-bar-group-04 =
    .label = 4
button-selection-bar-group-05 =
    .label = 5
button-selection-bar-group-06 =
    .label = 6
button-selection-bar-group-07 =
    .label = 7
button-selection-bar-group-08 =
    .label = 8
button-selection-bar-group-09 =
    .label = 9
button-selection-bar-group-10 =
    .label = 10
button-selection-bar-group =
    .tooltip = Control Group
    .tooltipdesc = Left-click to select this group.
    Double-click or Alt+click to jump the camera to the group.

    Ctrl+click to assign the current selection to this group.
    Shift+click to add this group to the current selection.
    Ctrl+Shift+click to add the selection into this group.
button-selection-bar-select-all =
    .label = Select All
    .tooltip = Select All Combat Units
    .tooltipdesc = First click selects combat units on screen.
    Click again to expand the selection across the whole map.
button-selection-bar-select-by-type =
    .label = Same Type
    .tooltip = Select Same Type
    .tooltipdesc = Expand the selection to other units of the same type.
    First click covers the screen, second click covers the whole map.

button-selection-bar-cycle-base =
    .label = Base
    .tooltip = Jump to Base
    .tooltipdesc = Cycle through and center on your base buildings.
button-selection-bar-to-selection =
    .label = Focus
    .tooltip = Jump to Selection
    .tooltipdesc = Center the viewport on the current selection.
button-selection-bar-to-last-event =
    .label = Event
    .tooltip = Jump to Last Radar Event
    .tooltipdesc = Center the viewport on the most recent radar ping.
button-selection-bar-cycle-harvesters =
    .label = Miner
    .tooltip = Cycle Harvesters
    .tooltipdesc = Cycle through and center on your harvesters.
button-selection-bar-remove-from-group =
    .label = Ungroup
    .tooltip = Remove from Control Group
    .tooltipdesc = Remove the selected units from their control group.
button-selection-bar-sell =
    .label = Sell
    .tooltip = Sell Mode
    .tooltipdesc = Enter sell mode and left-click a building to sell it.
button-selection-bar-repair =
    .label = Repair
    .tooltip = Repair Mode
    .tooltipdesc = Enter repair mode and left-click a building to repair it.
button-selection-bar-beacon =
    .label = Beacon
    .tooltip = Place Beacon
    .tooltipdesc = Place a beacon marker on the map.

button-selection-bar-auto-repair =
    .label = Auto-Repair
    .tooltip = Auto-Repair Mode
    .tooltipdesc = Toggle automatic building repair on or off.

button-command-bar-edit =
    .label = Edit
    .tooltip = Edit Command Bar
    .tooltipdesc = Enter edit mode: drag to reorder, click or right-click to show/hide commands.
    Click again to save and exit.
button-command-bar-collapse =
    .label = ▾
    .tooltip = Collapse Command Bar
    .tooltipdesc = Collapse the command bar to free more screen space.
button-command-bar-expand =
    .label = ▴
    .tooltip = Expand Command Bar
    .tooltipdesc = Expand to the full command bar with labels.
label-command-bar-edit-hint = Drag to reorder · Click to toggle · Right-click also toggles

# Original Red Alert 2 campaign mission names used by the private imported mission browser.
campaign-allied-title = Allied Campaign
campaign-soviet-title = Soviet Campaign
mission-allied-01-title = Lone Guardian
mission-allied-02-title = Eagle Dawn
mission-allied-03-title = Hail to the Chief
mission-allied-04-title = Last Chance
mission-allied-05-title = Dark Night
mission-allied-06-title = Liberty
mission-allied-07-title = Deep Sea
mission-allied-08-title = Free Gateway
mission-allied-09-title = Sun Temple
mission-allied-10-title = Mirage
mission-allied-11-title = Fallout
mission-allied-12-title = Chrono Storm
mission-soviet-01-title = Red Dawn
mission-soviet-02-title = Hostile Shore
mission-soviet-03-title = Big Apple
mission-soviet-04-title = Home Front
mission-soviet-05-title = City of Lights
mission-soviet-06-title = Sub-Divide
mission-soviet-07-title = Chrono Defense
mission-soviet-08-title = Desecration
mission-soviet-09-title = The Fox and the Hound
mission-soviet-10-title = Weathered Alliance
mission-soviet-11-title = Red Revolution
mission-soviet-12-title = Polar Storm

# Independently written NUKE HOUR intelligence for privately imported campaign missions.
mission-allied-01-theme = Harbor counterstrike and emergency defense of New York.
mission-allied-01-history = In this alternate 1970s, a surprise Soviet Atlantic crossing opens with a symbolic strike on Liberty Island. With the coastal command network disrupted, a small field team must buy time for the city to organize its defense.
mission-allied-01-objectives = Destroy the attacking Dreadnought group; reach and secure Fort Bradley; eliminate the local invasion base.
mission-allied-01-assets = Tanya is the initial field asset. A permanent base and additional Allied defenders become available only after contact with Fort Bradley.
mission-allied-01-notes = The Statue of Liberty and Tanya are mission-critical. This is a staged operation: no construction base is available during the opening phase.

mission-allied-02-theme = Airfield recovery and rapid airborne counterattack.
mission-allied-02-history = Soviet spearheads have occupied a key American air academy, cutting off a major reinforcement route across the continent. Recovering the field would restore Allied control of the central air corridor.
mission-allied-02-objectives = Penetrate the occupied academy; restore Allied control of the airfield; remove the Soviet forces holding the sector.
mission-allied-02-assets = Tanya and a limited insertion force begin the operation. Airborne reinforcements and captured infrastructure expand the force after the perimeter is breached.
mission-allied-02-notes = Preserve the airfield facilities and use mobility instead of attempting a frontal battle with the opening force.

mission-allied-03-theme = Defense of the national command authority in Washington.
mission-allied-03-history = A Soviet psychological-warfare detachment has reached the capital and is attempting to break the government without a prolonged siege. The defense must hold long enough to expose and dismantle the control network.
mission-allied-03-objectives = Protect the national leadership; locate the source of Soviet mind control; destroy the hostile command presence in Washington.
mission-allied-03-assets = An established Allied base, local defensive units, engineers, and conventional reinforcements are available.
mission-allied-03-notes = Civilian landmarks share the battlefield with military targets. Losing the protected command site ends the operation.

mission-allied-04-theme = Time-critical strike against the Chicago control complex.
mission-allied-04-history = Chicago has become the test site for a strategic psychic transmitter capable of subduing an entire metropolitan area. Allied command has one narrow window to land a force before the device reaches full power.
mission-allied-04-objectives = Establish a foothold; break through the city defenses; destroy the Psychic Amplifier before activation.
mission-allied-04-assets = An amphibious landing group, an MCV, and limited naval support form the initial force.
mission-allied-04-notes = The operation is timed. Protect the MCV and prioritize the amplifier over nonessential enemy positions.

mission-allied-05-theme = Covert sabotage of an occupied nuclear launch network.
mission-allied-05-history = Intelligence has located Soviet missile silos hidden inside an occupied European region. A conventional offensive would trigger an immediate launch, so a small night team must disable the complex from within.
mission-allied-05-objectives = Infiltrate the restricted zone; sabotage both nuclear missile sites; extract the surviving operatives.
mission-allied-05-assets = Tanya and covert-support personnel are available. There is no construction base and replacements are extremely limited.
mission-allied-05-notes = Detection can bring overwhelming reinforcements. Use disguises, demolition, and terrain cover rather than direct combat.

mission-allied-06-theme = Combined-arms liberation of the American capital.
mission-allied-06-history = With the Soviet control network weakened, Allied forces can attempt a full return to Washington. The battle is both military and political: reopening the capital will reconnect isolated resistance groups across the country.
mission-allied-06-objectives = Establish a functioning base; recover key districts; destroy the Soviet occupation command and its remaining forces.
mission-allied-06-assets = An MCV, infantry, armor, and scheduled Allied reinforcements support the offensive.
mission-allied-06-notes = Expect layered urban defenses. Secure power and production capacity before committing armor into the city center.

mission-allied-07-theme = Defense of Hawaii and destruction of an ocean-going invasion force.
mission-allied-07-history = The struggle has shifted into the Pacific, where Hawaii controls the sea lanes linking Allied industry and forward bases. A Soviet fleet is preparing to isolate the islands and open a route toward the west coast.
mission-allied-07-objectives = Hold the island installations; build a viable naval force; destroy the Soviet fleet and its supporting bases.
mission-allied-07-assets = A coastal base, shipyard access, ground defenses, and naval production are available.
mission-allied-07-notes = Anti-submarine coverage and ship repair are essential. Losing the island production core will make recovery difficult.

mission-allied-08-theme = Liberation of a mind-controlled city and reopening of the inland corridor.
mission-allied-08-history = Soviet control equipment has turned a major river city into a barrier between the eastern and western Allied commands. Local resistance can act only after the transmitter is disabled.
mission-allied-08-objectives = Establish a base outside the controlled district; destroy the Psychic Beacon; clear the Soviet garrison from the transport corridor.
mission-allied-08-assets = An MCV, a mobile ground detachment, and resistance support become available during the advance.
mission-allied-08-notes = Avoid unnecessary civilian losses. The city changes allegiance when the control signal is removed.

mission-allied-09-theme = Jungle raid on a Soviet archaeological weapons project.
mission-allied-09-history = Soviet researchers have occupied an ancient temple complex and adapted its unusual energy geometry for battlefield use. A small Allied expedition must prevent the site from becoming a new strategic weapon.
mission-allied-09-objectives = Reach the temple zone; disable the Soviet research operation; destroy the military garrison protecting the site.
mission-allied-09-assets = A compact special-operations force and limited local reinforcements are available; base construction is restricted.
mission-allied-09-notes = Dense terrain conceals both patrols and alternate routes. Preserve specialist units needed to breach the research area.

mission-allied-10-theme = Defense of Einstein's Black Forest research network.
mission-allied-10-history = Allied research teams have dispersed prototype work across the Black Forest to keep it beyond the reach of strategic bombardment. Soviet armored columns are now converging on the laboratories from several directions.
mission-allied-10-objectives = Keep the research sites operational; stop each Soviet attack group; eliminate the bases coordinating the offensive.
mission-allied-10-assets = Multiple Allied positions, defensive forces, advanced armor, and production facilities are available.
mission-allied-10-notes = The front is wide. Reinforce threatened laboratories instead of concentrating every unit at one base.

mission-allied-11-theme = Chronosphere-assisted assault on a Caribbean nuclear complex.
mission-allied-11-history = The remaining Soviet nuclear force has been consolidated on fortified islands close to the American mainland. Allied command plans to bypass the surrounding fleet by using experimental displacement technology.
mission-allied-11-objectives = Establish the forward base; use the Chronosphere to cross the defenses; destroy the nuclear launch capability.
mission-allied-11-assets = An Allied base group, naval support, advanced technology, and Chronosphere access are available.
mission-allied-11-notes = Coordinate transported units carefully: displacement without anti-air and repair support can strand the assault force.

mission-allied-12-theme = Final strategic assault on the Soviet command center in Moscow.
mission-allied-12-history = With Soviet expeditionary armies cut off, the war can be ended only by removing the command structure that launched the invasion. The Allies prepare a high-risk strike into the most heavily defended city in Europe.
mission-allied-12-objectives = Create a secure arrival zone; break the defenses surrounding the capital; neutralize the Soviet high command.
mission-allied-12-assets = A veteran combined-arms force, advanced Allied production, and strategic displacement support are available.
mission-allied-12-notes = Expect superweapons and elite defenders. Maintain power redundancy and protect the technology enabling reinforcement.

mission-soviet-01-theme = Decapitation strike against the American military command.
mission-soviet-01-history = In this alternate opening of the war, Soviet forces land near Washington before the Allied coalition can fully mobilize. Capturing the military center would turn a surprise attack into a continental campaign.
mission-soviet-01-objectives = Establish the invasion force; breach Washington's defenses; destroy the Pentagon command complex.
mission-soviet-01-assets = Soviet infantry, armor, engineers, and a deployable construction force support the opening attack.
mission-soviet-01-notes = Advance quickly before Allied production stabilizes. Preserve engineers for infrastructure that can accelerate the assault.

mission-soviet-02-theme = Amphibious seizure of a fortified Florida coast.
mission-soviet-02-history = The southern coastline protects naval routes and airfields needed for the Soviet advance inland. An amphibious landing must secure enough ground for heavy reinforcements to arrive.
mission-soviet-02-objectives = Land the initial force; establish a coastal base; destroy the Allied fleet and defenders controlling the sector.
mission-soviet-02-assets = Landing craft, naval units, an MCV, and follow-on ground reinforcements are available.
mission-soviet-02-notes = Secure anti-air and production before moving away from the beachhead. The transport fleet cannot replace a lost MCV.

mission-soviet-03-theme = Capture of New York and deployment of a psychic occupation system.
mission-soviet-03-history = Rather than destroy the largest American city, Soviet command intends to use it as a demonstration of controlled occupation. The plan depends on acquiring Allied research and protecting a newly installed transmitter.
mission-soviet-03-objectives = Capture the designated Allied laboratory; construct the Psychic Beacon; defend it until the city is subdued.
mission-soviet-03-assets = A Soviet base force, engineers, armor, and urban reinforcements are available.
mission-soviet-03-notes = The laboratory must be captured, not destroyed. Prepare layered defenses before the beacon becomes operational.

mission-soviet-04-theme = Coastal defense of Vladivostok against an Allied-backed Korean attack.
mission-soviet-04-history = The Allied coalition attempts to open a second front in the Soviet Far East by striking the Pacific fleet at anchor. Holding Vladivostok is essential to keep the eastern sea routes open.
mission-soviet-04-objectives = Defend the harbor installations; repel the landing forces; destroy the hostile fleet and its shore support.
mission-soviet-04-assets = A Soviet coastal base, naval production, submarines, and defensive ground forces are available.
mission-soviet-04-notes = Watch both sea approaches. Repair damaged ships and prevent enemy carriers from operating unchallenged.

mission-soviet-05-theme = Urban power projection through an improvised Tesla network.
mission-soviet-05-history = Paris has become a communications hub for the European Allied resistance. Soviet engineers propose turning the city's tallest landmark into a continent-scale symbol of electrical domination.
mission-soviet-05-objectives = Reach and energize the Eiffel Tower; use the resulting Tesla field to break the city defenses; eliminate organized Allied resistance.
mission-soviet-05-assets = Tesla Troopers, engineers, armored support, and a limited Soviet base are available.
mission-soviet-05-notes = Protect the engineers and power supply. The landmark is useful only after it is successfully energized.

mission-soviet-06-theme = Naval encirclement and division of the Pacific defense line.
mission-soviet-06-history = Allied fleets are using island bases to split Soviet shipping into isolated groups. A concentrated counterattack must destroy the naval screen before it can be reinforced.
mission-soviet-06-objectives = Build naval superiority; destroy the Allied fleet; remove the island bases supporting the blockade.
mission-soviet-06-assets = A developed Soviet base, shipyards, submarines, Dreadnought access, and ground production are available.
mission-soviet-06-notes = Scout for hidden naval units and protect the shipyards. Long-range bombardment still requires screening vessels.

mission-soviet-07-theme = Defense of a mountain research base against Chronosphere raids.
mission-soviet-07-history = Allied displacement experiments now allow strike groups to appear inside supposedly secure territory. A Soviet technology complex in the Urals has become the first target of this new doctrine.
mission-soviet-07-objectives = Keep the research complex intact; defeat successive Chronosphere incursions; destroy or disable the Allied staging operation.
mission-soviet-07-assets = A fortified Soviet base, advanced defenses, armor, and local production are available.
mission-soviet-07-notes = Attacks can bypass the perimeter. Maintain mobile reserves inside the base and keep power coverage redundant.

mission-soviet-08-theme = Return to Washington and destruction of the Allied political symbol.
mission-soviet-08-history = Allied forces have reoccupied the capital and present it as proof that the invasion has failed. Soviet command orders a renewed strike designed to shatter that confidence before it spreads.
mission-soviet-08-objectives = Re-enter Washington; overcome the restored defenses; destroy the White House command site.
mission-soviet-08-assets = A Soviet construction group, veteran armor, infantry, and specialist support are available.
mission-soviet-08-notes = Allied urban defenses are stronger than during the first attack. Preserve siege assets for the central district.

mission-soviet-09-theme = Covert capture of the American president.
mission-soviet-09-history = The Allied coalition is held together by a single public leader. Soviet intelligence plans a quiet operation: control the surrounding security detail and take the president alive before an evacuation can begin.
mission-soviet-09-objectives = Penetrate the protected compound; neutralize or control the guards; capture the president without killing him.
mission-soviet-09-assets = Yuri, psychic infantry, covert personnel, and a tightly limited support force are available.
mission-soviet-09-notes = The target must survive. Avoid indiscriminate weapons near the compound and protect the units capable of mind control.

mission-soviet-10-theme = Temporary battlefield alliance against Yuri's breakaway army.
mission-soviet-10-history = Evidence of a private psychic army forces former enemies into a narrow tactical cooperation. Neither side trusts the other, but allowing the control network to mature would make conventional victory irrelevant.
mission-soviet-10-objectives = Stabilize the joint front; destroy Yuri's control facilities; eliminate the breakaway forces in the region.
mission-soviet-10-assets = A Soviet base group operates alongside limited Allied support and captured technology opportunities.
mission-soviet-10-notes = Friendly factions have separate positions and vulnerabilities. Do not rely on allied units to defend the Soviet production core.

mission-soviet-11-theme = Assault on Yuri's fortified command inside Moscow.
mission-soviet-11-history = Yuri has converted the heart of the Soviet state into a personal stronghold and surrounded it with loyal troops and psychic defenses. Retaking Moscow is now an internal war for control of the entire arsenal.
mission-soviet-11-objectives = Establish a loyalist base; break Yuri's defensive rings; destroy his Kremlin command and remaining forces.
mission-soviet-11-assets = Veteran Soviet armor, elite infantry, advanced production, and strategic weapons are available.
mission-soviet-11-notes = Expect mind control and attacks from several directions. Use expendable screens and long-range fire against psychic defenses.

mission-soviet-12-theme = Final Arctic offensive against the Allied Chronosphere network.
mission-soviet-12-history = The last Allied strategic complex lies on the Alaskan coast, where it can transport armies directly into Soviet territory. A polar assault must cross heavily defended ground before the next displacement wave begins.
mission-soviet-12-objectives = Secure an Arctic beachhead; destroy the Allied bases guarding the coast; eliminate the Chronosphere complex.
mission-soviet-12-assets = A full Soviet invasion force with an MCV, armor, aircraft, naval support, and late-war technology is available.
mission-soviet-12-notes = The enemy can reinforce distant sectors instantly. Protect production and power while advancing on the Chronosphere itself.
campaign-browser-title = Campaign Operations
campaign-browser-map = Operational Area
campaign-browser-intel = Mission Intelligence

## Campaign runtime prompts follow the selected UI language, not imported CSF language.
retail-mission-prefix = Mission
retail-mission-all01a = Objective 1: Destroy the four Soviet Dreadnoughts.
retail-mission-all01b = Objective 2: Reach Fort Bradley.
retail-mission-all01h = Objective 3: Destroy the Soviet supply base.
retail-mission-all01i = Warning: Soviet forces are approaching.
retail-mission-all01q = Battlefield control is online.
retail-mission-all01f = Train an Engineer at the Barracks, then send them into the bridge repair hut.
retail-mission-all01l = SEALs can swim and use demolition charges, like Tanya.
retail-mission-all01m = Transports carry infantry. Use the deploy command to unload passengers.
retail-mission-all01n = Chrono Miners collect ore and teleport back to the refinery.
retail-mission-all01o = Open the infantry production category to see available units.
retail-mission-all01p = Send an Engineer into the bridge repair hut to restore the bridge.
retail-mission-all01s = Use the deploy command on a garrisoned building to evacuate its infantry.
retail-mission-all01t = Use the deploy command to switch GIs between mobile and fortified positions.
retail-mission-all01u = These GIs have deployed their heavy machine guns.
retail-speech-allied-01-new-objective = New mission objective received.
retail-speech-allied-01-protect-statue = Protect the Statue of Liberty and repel the Soviet warships.
retail-speech-allied-01-reach-fort = Reach Fort Bradley and rendezvous with the Allied defenders.
retail-speech-allied-01-control-fort = Fort Bradley reached. Transferring base command to your control.
retail-speech-allied-01-establish-control = Establish battlefield control.
retail-speech-allied-01-control-online = Battlefield control is online.
retail-speech-allied-01-reinforcements = Allied reinforcements have arrived.
retail-speech-allied-01-objective-achieved = Primary objective achieved.
retail-speech-allied-01-critical-structure-lost = A critical structure has been lost.
retail-speech-allied-01-tanya-lost = Tanya has been lost. Mission failed.
retail-speech-allied-01-bridge-destroyed = The bridge is destroyed. An Engineer can repair it from the bridge hut.
retail-speech-allied-01-repair-bridge = Send an Engineer to repair the bridge.
retail-speech-allied-01-urban-warning = Soviet forces are advancing through the city.
retail-speech-allied-01-barrel-warning = Explosive barrels may detonate when hit. Keep your units clear.
retail-speech-allied-01-hidden-infantry = A hidden Allied infantry squad has been found.
retail-speech-allied-01-engineer-ready = Engineer ready.
retail-mission-all05g = An Allied patrol has been located.
retail-mission-all05k = Tanya has been killed. A critical unit has been lost.
retail-mission-objective1 = Objective 1 complete.
retail-mission-sov01a = Objective 1: Destroy the Pentagon.
retail-mission-sov1b = Send an Engineer into a bridge repair hut to repair the bridge.
retail-mission-sov1c = Garrison civilian buildings with infantry to establish defensive positions.
retail-mission-sov1e = Your base is low on power. Build more power plants.
retail-mission-sov1g = Capture the airport with an Engineer to gain access to paratroopers.
retail-mission-sov1h = Victory monument, Washington, D.C.
retail-mission-sov11e = You have reached a hidden area.
retail-mission-sov11g = An upgrade crate has been found.
retail-mission-sov11k = Hidden-area marker: TSC & ACC.
retail-mission-sov11f = Hidden-area code: 13567.
notification-system-prefix = Battlefield Control
button-server-information = Server info
label-server-information-empty = No room description has been provided by this server.

population-unlimited = Unlimited
population-player-label = Units per player
population-total-label = Units in room
population-description = Optional unit limits, including queued units. Presets are not device safety guarantees. Unlimited is the default; missions are unaffected.
population-status = Units: { $current } + { $reserved } queued / { $limit }
population-total-status = Room: { $current } + { $reserved } queued / { $limit }
population-player-blocked = Player unit limit reached. Cancel orders or free capacity.
population-total-blocked = Room unit limit reached. Wait for capacity.
population-blocked = Unit limit reached. Production waits for capacity.
population-feedback = { $status }

label-ranked-heading-ready = Ranked Match
label-ranked-heading-queued = Searching
label-ranked-heading-found = Match Found
label-ranked-heading-accepted = Waiting for Opponent
label-ranked-heading-connecting = Connecting

## ranked registration
label-ranked-registration-title = Create Account
label-ranked-confirm-password = Confirm password
button-ranked-register-submit = Confirm Create
button-ranked-return-login = Back to Sign In
label-ranked-registration-hint = Username: 3–24. Password: 12–128. Confirm it below.
label-ranked-registering = Creating your account…
label-ranked-error-username-length = Username must contain 3–24 characters.
label-ranked-error-username-format = Start with a letter. Use letters, Chinese characters, digits or _.
label-ranked-error-password-length = Password must contain 12–128 characters.
label-ranked-error-password-match = The two passwords do not match.
label-ranked-error-username-taken = This username is already in use. Choose another.
label-ranked-error-account-input = Account details were rejected. Check the username and password requirements.
label-ranked-error-rate-limit = Too many attempts. Please wait and try again.
label-ranked-recovery-heading = Account created. Save these recovery codes before continuing.
button-ranked-recovery-continue = Saved — Continue

label-ranked-error-device-after-register = Account created, but device verification failed. Return to sign-in and try logging in.

population-runtime-description = The host can change the room total during play. Existing units remain; production waits when over the new limit.

loadscreen-preparing-maps = Preparing maps
loadscreen-preparing-campaign = Preparing campaign missions

## AI difficulty presets
ai-settings-tab = AI Difficulty
ai-settings-tab-short = AI
ai-settings-preset = Official and custom presets
ai-settings-official = Select Edit to customize a copy of this preset.
ai-settings-editing = Editing a copy. Save to keep your changes.
ai-settings-bonuses-static = Mining income / production speed
ai-settings-bonuses = Mining: { $income }%    Production: { $speed }%
ai-settings-next-game = Changes apply when selected for a new match. Host controls multiplayer AI.
ai-settings-create = Create a named copy
ai-settings-edit = Edit
ai-settings-delete = Delete custom preset
ai-settings-delete-title = Delete AI preset
ai-settings-delete-prompt = Delete this saved preset? Existing matches keep their settings.
ai-settings-default = Use as default when filling bot slots
ai-settings-name = Custom preset name
ai-settings-style = Play style
ai-style-balanced = Balanced
ai-style-defensive = Defensive
ai-style-rush = Rush
ai-settings-interval = Attack interval (seconds)
ai-settings-wave = Target troops per attack wave
ai-settings-expansion = Expansion level (1–4)
ai-settings-income = Mining income (%)
ai-settings-speed = Production speed (%)
ai-settings-reset = Restore base tier parameters
ai-settings-save = Save preset
ai-settings-cancel = Cancel editing
ai-settings-invalid-name = Use a unique, non-empty name (maximum 32 presets).
ai-settings-saved = Preset saved. Select it in a bot slot to use it.
ai-settings-copy-name = Copy
ai-difficulty-custom = Custom
ai-difficulty-beginner = Beginner
ai-difficulty-easy = Easy
ai-difficulty-normal = Normal
ai-difficulty-hard = Hard
ai-difficulty-brutal = Brutal
ai-difficulty-expert = Expert
ai-difficulty-master = Master
ai-difficulty-nightmare = Nightmare

ai-settings-custom-status = Custom (based on { $base })
ai-lobby-summary-title = AI configuration
ai-lobby-summary-view = View AI configuration
ai-lobby-summary-close = Close
ai-lobby-summary-body = { $name }
    Base: { $base } · { $style } · Attack interval: { $interval }s
    Wave: { $wave } units · Expansion: { $expansion }/4
    Mining: { $income }% · Production speed: { $speed }%

checkbox-build-tech =
    .label = Build tech facilities
    .description = Complete a Battle Lab to build a Tech Machine Shop, Secret Lab and Tech Power Plant. One of each per player.

replay-archive-empty = No matching replays
replay-archive-select = Select a replay to view details
replay-archive-filter-toggle = List / Filters

replay-recording-option = Automatically save match replays
replay-recording-hint = Off by default; applies to new matches. Uses storage, not video recording.

ios-memory-mode-label = Memory (restart)
ios-memory-mode-automatic = Automatic
ios-memory-mode-standard = Standard
ios-memory-mode-low = Low memory

button-mouse-settings = Mouse settings · buttons and wheel

## Compact superweapon names (60px support-power icons; full names remain in tooltips)
support-power-icon-lightning = Lightning
support-power-icon-chrono = Chronoshift
support-power-icon-iron = Iron Curtain
support-power-icon-force-shield = Force Shield
support-power-icon-nuke = Nuke
support-power-icon-genetic = Mutator
support-power-icon-psychic = Psychic

button-home-load-save = Load Saved Game

button-battle-records = Battle Records

replay-cover-caption = Theme illustration · not a match screenshot
replay-mode-skirmish = Skirmish
replay-mode-multiplayer = Multiplayer
replay-archive-title = Battle Records
replay-mode-campaign = Campaign

replay-archive-subtitle = REPLAY ARCHIVE  /  Review your battles
replay-archive-filters = Filters
replay-archive-manage = Manage
replay-archive-done = Done
replay-archive-watch = Watch replay
replay-archive-incompatible = Unable to play this record
replay-archive-return = Back to records
replay-archive-manage-hint = Changes apply to the selected record.
replay-version-legacy = An older game core
replay-map-unknown = Unknown map

replay-map-preview-missing = Preview unavailable
replay-search-hint = Search map, player or record name
replay-real-map-caption = Map preview
replay-result-count = { $count } records
replay-outcome-unrecorded = Result not recorded
replay-winners = Winner: { $players }


superweapon-bans-label = Ban superweapons
superweapon-bans-description = Select any number of superweapons to prevent their construction, even with unrestricted technology. Select again to allow; click outside to close.
superweapon-bans-count-0 = None banned
superweapon-bans-count-1 = 1 banned
superweapon-bans-count-2 = 2 banned
superweapon-bans-count-3 = 3 banned
superweapon-bans-count-4 = 4 banned
superweapon-bans-count-5 = 5 banned
superweapon-bans-count-6 = 6 banned

button-command-bar-cancel-build =
    .label = Cancel
    .tooltip = Cancel Build
    .tooltipdesc = Cancel placement first; otherwise cancel the current production category.
button-command-bar-escape =
    .label = Esc
    .tooltip = Escape
    .tooltipdesc = Exit the current action, using the keyboard Escape behavior.

skirmish-heroes-label = Unlock hidden heroes
skirmish-heroes-description = Allow Arnold, Rambo and Clint to be built at barracks in local skirmishes. Original hero statistics; unavailable in multiplayer.
skirmish-heroes-settings-hint = Local only; one of each hero.
label-settings-skirmish-section = Skirmish

skirmish-elite-production-label = Elite production
skirmish-elite-production-description = Newly produced units that can gain ranks spawn as elite for all sides in this local skirmish.

replay-auto-record = Record new battles

button-game-recommendations = Discover Games
game-recommendation-ra2-name = Red Alert 2 · Yuri’s Revenge
game-recommendation-ra2-detail = RTS · Public download
    iOS / iPadOS / Android / macOS
game-recommendation-ra95-name = Red Alert 95
game-recommendation-ra95-detail = RTS · Testing in preparation
    iOS / iPadOS
game-recommendation-diablo-name = Diablo I
game-recommendation-diablo-detail = Action RPG · Public download
    iOS / iPadOS · Import owned game data
game-recommendation-mm7-name = Might and Magic VII
game-recommendation-mm7-detail = RPG · Project details in progress
    Platforms to be announced
game-recommendation-hoi4-name = Hearts of Iron IV
game-recommendation-hoi4-detail = Grand strategy · Open testing
    iOS / iPadOS

label-touch-joystick-speed = Virtual joystick pan speed

checkbox-touch-joystick-invert-x = Joystick X axis inverted

checkbox-touch-joystick-invert-y = Joystick Y axis inverted

checkbox-touch-pan-invert-x = Two-finger pan X axis inverted

checkbox-touch-pan-invert-y = Two-finger pan Y axis inverted

button-command-bar-deselect =
    .label = Deselect
    .tooltip = Clear current selection
    .tooltipdesc = Clear selected buildings and units without stopping their orders.

# Poster lobby
lobby-poster-back = Back
lobby-poster-room = Room
lobby-poster-settings = Room settings
lobby-poster-manage = Players
lobby-poster-chat = Chat
lobby-poster-ready = Ready
lobby-poster-unready = Not ready
lobby-poster-waiting = Waiting
lobby-poster-closed = Closed
lobby-poster-empty = Empty seat
lobby-poster-color = Color
lobby-poster-no-team = No team
lobby-poster-random = Random
lobby-poster-country = Country
lobby-poster-team = Team
lobby-poster-spawn = Position
lobby-poster-cancel = Cancel

lobby-poster-multiplayer = Multiplayer

campaign-guidance-overall = Overall objective: { $text }
campaign-guidance-current = Current task: { $text }
campaign-guidance-scripted-opening = Scripted deployment in progress. Unit control and construction are temporarily unavailable; wait for the handoff.
campaign-guidance-control-ready = Battlefield control is available. Select your units to issue orders. Construction requires an available construction yard and the mission's prerequisites.
campaign-guidance-hollywood-deploy = You now control your forces. Select and deploy your MCV on clear ground to establish a base.
campaign-guidance-hollywood-grinders = Destroy the city’s Grinders ({ $destroyed } / 4).
campaign-guidance-reinforcements = Reinforcements are arriving. Wait for their deployment to finish.
campaign-guidance-handoff = { $count } units are ready for your orders. The camera has moved to their position.
campaign-guidance-handoff-notice = { $count } units are ready for your orders.

# Campaign objectives and initial player instructions
campaign-yr-allied-title = Yuri’s Revenge — Allied
campaign-yr-soviet-title = Yuri’s Revenge — Soviet
mission-yr-allied-01-title = Time Lapse
mission-yr-allied-01-theme = Capture power plants to power the Time Machine, then send Tanya to destroy the Alcatraz Psychic Dominator.
mission-yr-allied-01-history = Yuri’s Revenge expansion campaign.
mission-yr-allied-01-objectives = Capture power plants to power the Time Machine, then send Tanya to destroy the Alcatraz Psychic Dominator.
mission-yr-allied-01-initial-task = If an Engineer is inside an IFV, select it and use Deploy to unload, then capture the power plants. Do not destroy them.
mission-yr-allied-01-assets = Use the forces and construction options granted by this mission.
mission-yr-allied-01-notes = Mission script compatibility is still being verified; completion is not yet confirmed.
mission-yr-allied-02-title = Hollywood and Vain
mission-yr-allied-02-theme = Destroy the city Grinders, then eliminate Yuri’s buildings.
mission-yr-allied-02-history = Yuri’s Revenge expansion campaign.
mission-yr-allied-02-objectives = Destroy the city Grinders, then eliminate Yuri’s buildings.
mission-yr-allied-02-initial-task = Locate and destroy the city Grinders while preserving your forces.
mission-yr-allied-02-assets = Use the forces and construction options granted by this mission.
mission-yr-allied-02-notes = Mission script compatibility is still being verified; completion is not yet confirmed.
mission-yr-allied-03-title = Power Play
mission-yr-allied-03-theme = Destroy Yuri’s Nuclear Silo.
mission-yr-allied-03-history = Yuri’s Revenge expansion campaign.
mission-yr-allied-03-objectives = Destroy Yuri’s Nuclear Silo.
mission-yr-allied-03-initial-task = Organize your defenses and attack force; locate the Nuclear Silo.
mission-yr-allied-03-assets = Use the forces and construction options granted by this mission.
mission-yr-allied-03-notes = Mission script compatibility is still being verified; completion is not yet confirmed.
mission-yr-allied-04-title = Tomb Raided
mission-yr-allied-04-theme = Rescue Einstein, then destroy Yuri’s eastern main base.
mission-yr-allied-04-history = Yuri’s Revenge expansion campaign.
mission-yr-allied-04-objectives = Rescue Einstein, then destroy Yuri’s eastern main base.
mission-yr-allied-04-initial-task = Reach the secret base near the Great Pyramid and rescue Einstein.
mission-yr-allied-04-assets = Use the forces and construction options granted by this mission.
mission-yr-allied-04-notes = Mission script compatibility is still being verified; completion is not yet confirmed.
mission-yr-allied-05-title = Clones Down Under
mission-yr-allied-05-theme = Destroy the southern cloning facility, then eliminate Yuri’s remaining forces.
mission-yr-allied-05-history = Yuri’s Revenge expansion campaign.
mission-yr-allied-05-objectives = Destroy the southern cloning facility, then eliminate Yuri’s remaining forces.
mission-yr-allied-05-initial-task = Prepare coastal defenses against Boomers and advance toward the southern cloning facility.
mission-yr-allied-05-assets = Use the forces and construction options granted by this mission.
mission-yr-allied-05-notes = Mission script compatibility is still being verified; completion is not yet confirmed.
mission-yr-allied-06-title = Trick or Treaty
mission-yr-allied-06-theme = Defend Parliament, then destroy Yuri’s base.
mission-yr-allied-06-history = Yuri’s Revenge expansion campaign.
mission-yr-allied-06-objectives = Defend Parliament, then destroy Yuri’s base.
mission-yr-allied-06-initial-task = Deploy defenses around Parliament. Engineers can repair it.
mission-yr-allied-06-assets = Use the forces and construction options granted by this mission.
mission-yr-allied-06-notes = Mission script compatibility is still being verified; completion is not yet confirmed.
mission-yr-allied-07-title = Brain Dead
mission-yr-allied-07-theme = Build a Soviet Radar, then destroy the Antarctic Psychic Dominator and Yuri’s forces.
mission-yr-allied-07-history = Yuri’s Revenge expansion campaign.
mission-yr-allied-07-objectives = Build a Soviet Radar, then destroy the Antarctic Psychic Dominator and Yuri’s forces.
mission-yr-allied-07-initial-task = Protect your base and build a Soviet Radar to receive the next objective.
mission-yr-allied-07-assets = Use the forces and construction options granted by this mission.
mission-yr-allied-07-notes = Mission script compatibility is still being verified; completion is not yet confirmed.
mission-yr-soviet-01-title = Time Shift
mission-yr-soviet-01-theme = Capture and power the Time Machine, defend it, then destroy the Psychic Dominator.
mission-yr-soviet-01-history = Yuri’s Revenge expansion campaign.
mission-yr-soviet-01-objectives = Capture and power the Time Machine, defend it, then destroy the Psychic Dominator.
mission-yr-soviet-01-initial-task = Destroy the Allied navy and Grand Cannons to open the route to the Time Machine.
mission-yr-soviet-01-assets = Use the forces and construction options granted by this mission.
mission-yr-soviet-01-notes = Mission script compatibility is still being verified; completion is not yet confirmed.
mission-yr-soviet-02-title = Deja Vu
mission-yr-soviet-02-theme = Break through the German border outposts and destroy Einstein’s Lab and Chronosphere.
mission-yr-soviet-02-history = Yuri’s Revenge expansion campaign.
mission-yr-soviet-02-objectives = Break through the German border outposts and destroy Einstein’s Lab and Chronosphere.
mission-yr-soviet-02-initial-task = Gather your forces and destroy the German border outposts.
mission-yr-soviet-02-assets = Use the forces and construction options granted by this mission.
mission-yr-soviet-02-notes = Mission script compatibility is still being verified; completion is not yet confirmed.
mission-yr-soviet-03-title = Brain Wash
mission-yr-soviet-03-theme = Destroy the Psychic Beacon, the Psychic Dominator and Yuri’s remaining forces.
mission-yr-soviet-03-history = Yuri’s Revenge expansion campaign.
mission-yr-soviet-03-objectives = Destroy the Psychic Beacon, the Psychic Dominator and Yuri’s remaining forces.
mission-yr-soviet-03-initial-task = Locate and destroy the Psychic Beacon. Watch for ambushes and snipers.
mission-yr-soviet-03-assets = Use the forces and construction options granted by this mission.
mission-yr-soviet-03-notes = Mission script compatibility is still being verified; completion is not yet confirmed.
mission-yr-soviet-04-title = Romanov on the Run
mission-yr-soviet-04-theme = Find and rescue Romanov, escort him to the airport and clear Yuri’s airport defenses.
mission-yr-soviet-04-history = Yuri’s Revenge expansion campaign.
mission-yr-soviet-04-objectives = Find and rescue Romanov, escort him to the airport and clear Yuri’s airport defenses.
mission-yr-soviet-04-initial-task = Find Romanov before Yuri’s troops reach him.
mission-yr-soviet-04-assets = Use the forces and construction options granted by this mission.
mission-yr-soviet-04-notes = Mission script compatibility is still being verified; completion is not yet confirmed.
mission-yr-soviet-05-title = Escape Velocity
mission-yr-soviet-05-theme = Establish a base, destroy Yuri’s Submarine Pen and eliminate his land forces.
mission-yr-soviet-05-history = Yuri’s Revenge expansion campaign.
mission-yr-soviet-05-objectives = Establish a base, destroy Yuri’s Submarine Pen and eliminate his land forces.
mission-yr-soviet-05-initial-task = Choose a safe landing zone, establish your base and prepare defenses.
mission-yr-soviet-05-assets = Use the forces and construction options granted by this mission.
mission-yr-soviet-05-notes = Mission script compatibility is still being verified; completion is not yet confirmed.
mission-yr-soviet-06-title = To the Moon
mission-yr-soviet-06-theme = Establish a lunar base and destroy Yuri’s Lunar Command Center and remaining buildings.
mission-yr-soviet-06-history = Yuri’s Revenge expansion campaign.
mission-yr-soviet-06-objectives = Establish a lunar base and destroy Yuri’s Lunar Command Center and remaining buildings.
mission-yr-soviet-06-initial-task = Find a suitable base location and protect your arriving forces.
mission-yr-soviet-06-assets = Use the forces and construction options granted by this mission.
mission-yr-soviet-06-notes = Mission script compatibility is still being verified; completion is not yet confirmed.
mission-yr-soviet-07-title = Head Games
mission-yr-soviet-07-theme = Destroy Yuri’s Fortress.
mission-yr-soviet-07-history = Yuri’s Revenge expansion campaign.
mission-yr-soviet-07-objectives = Destroy Yuri’s Fortress.
mission-yr-soviet-07-initial-task = Establish defenses and scout. Neutralizing Psychic Beacons can free controlled bases.
mission-yr-soviet-07-assets = Use the forces and construction options granted by this mission.
mission-yr-soviet-07-notes = Mission script compatibility is still being verified; completion is not yet confirmed.
mission-allied-01-initial-task = Destroy the attacking Dreadnought group.
mission-allied-02-initial-task = Penetrate the occupied academy.
mission-allied-03-initial-task = Protect the national leadership.
mission-allied-04-initial-task = Establish a foothold.
mission-allied-05-initial-task = Infiltrate the restricted zone.
mission-allied-06-initial-task = Establish a functioning base.
mission-allied-07-initial-task = Hold the island installations.
mission-allied-08-initial-task = Establish a base outside the controlled district.
mission-allied-09-initial-task = Reach the temple zone.
mission-allied-10-initial-task = Keep the research sites operational.
mission-allied-11-initial-task = Establish the forward base.
mission-allied-12-initial-task = Create a secure arrival zone.
mission-soviet-01-initial-task = Establish the invasion force.
mission-soviet-02-initial-task = Land the initial force.
mission-soviet-03-initial-task = Capture the designated Allied laboratory.
mission-soviet-04-initial-task = Defend the harbor installations.
mission-soviet-05-initial-task = Reach and energize the Eiffel Tower.
mission-soviet-06-initial-task = Build naval superiority.
mission-soviet-07-initial-task = Keep the research complex intact.
mission-soviet-08-initial-task = Re-enter Washington.
mission-soviet-09-initial-task = Penetrate the protected compound.
mission-soviet-10-initial-task = Stabilize the joint front.
mission-soviet-11-initial-task = Establish a loyalist base.
mission-soviet-12-initial-task = Secure an Arctic beachhead.

# Retail expansion stage instructions (selected UI language)
retail-mission-alcatraz = Objective: Swim Tanya to Alcatraz Island and destroy the Psychic Dominator
retail-mission-yrcarrierbackup = Tanya has fallen. Use the carrier reinforcements to destroy the Psychic Dominator on Alcatraz.
retail-mission-all6obj1 = Objective 1: Defend Parliament from Assault.
retail-mission-all6obj2 = Objective 2: Destroy Yuri's Base.
retail-mission-yrparliamentcounterattack = Destroy Yuri’s structures while keeping Parliament intact.
retail-mission-allybeacon = Hint: Capture or Destroy the Psychic Beacon in the Allied Base to release them from Yuri's control.
retail-mission-attack3 = WARNING - Do not attack Power Plants!
retail-mission-boomerattack = WARNING - Yuri is sending Boomer subs our way! Prepare for confrontation!
retail-mission-buildbase = Objective: Find a location to set up base
retail-mission-combowarn01 = WARNING - Yuri has begun mixing the technologies at his disposal.
retail-mission-combowarn02 = Make ready for these attacks.
retail-mission-derrickhint = Hint: Send engineers into the oil derricks in the East to increase cash flow
retail-mission-destroycloning = Objective: Destroy Yuri's Cloning facility in the South
retail-mission-destroylunarcommand = Objective: Locate and destroy Yuri's Lunar Command Center
retail-mission-destroyyuri04a = Objective: Destroy Yuri's main base in the East
retail-mission-destroyyuri04s = Objective: Destroy Yuri's base around the airport so Romanov can be safely evacuated
retail-mission-destroyyuri05a = Objective: Destroy Yuri's remaining forces.
retail-mission-destroyyuri06s = Objective: Destroy all remaining Yuri buildings
retail-mission-domarmed = The Psychic Dominator is now armed!!!
retail-mission-dominatorselfdestruct = Psychic Dominator Self Destruct
retail-mission-findromanov = Objective: Locate Premier Romanov before Yuri's troops do
retail-mission-genewarn = WARNING - Yuri's Genetic Mutator mutates normal soldiers, turning them into Brutes under Yuri's control.
retail-mission-getpower = Objective: Capture Power Plants to bring the Time Machine online
retail-mission-grinders = Objective: Destroy all Grinders in the city
retail-mission-hikboaeo = KBO AEO
retail-mission-hintdom = Hint: Capturing Power Plants will stop the Psychic Dominator
retail-mission-hintpowr = Hint: Capture Power Plants with Engineers
retail-mission-killnuke = Objective: Destroy Yuri's Nuclear Silo
retail-mission-killpd = Objective: Destroy the Psychic Dominator on Antarctica
retail-mission-killyuri = Destroy all of Yuri's structures
retail-mission-lax = Optional support: Clear the defenses around LAX, then capture the airport with an Engineer to unlock paratroopers.
retail-mission-lostall = All Soviet forces lost
retail-mission-loststct = Critical Structure Lost
retail-mission-lostunit = Critical Unit Lost
retail-mission-moreengn = Engineers have arrived near the Time Machine
retail-mission-moretrps = More of our troops have arrived on the beach
retail-mission-obj1comp = Objective 1 Complete.
retail-mission-obj2comp = Objective 2 Complete.
retail-mission-obj3comp = Objective 3 Complete.
retail-mission-obj4comp = Objective 4 Complete.
retail-mission-objcompletesov04md = Objective Complete
retail-mission-parlhint = Hint: Repair Parliament with an Engineer
retail-mission-psychictowers = WARNING - Psychic Towers can mind control enemy units that get too close to them!
retail-mission-radar = Objective: Build a Soviet Radar Dish
retail-mission-recoverromanov = Objective: Rescue Romanov from Yuri's control
retail-mission-rescueeinstein = Objective: Rescue Einstein from Yuri's secret base near the Great Pyramid
retail-mission-rexyfrnd = Rexy is now your friend to the end!
retail-mission-rexyhelp = Rexy is trapped! Won't you help him?
retail-mission-scrttech = Secret Technology Acquired!
retail-mission-secrtlab = Secret Laboratory Acquired!
retail-mission-sov07obj01 = Objective: Destroy Yuri's Fortress.
retail-mission-yrfortressbackdoor = A route into the rear of Yuri's fortress has been revealed.
retail-mission-sov1obj1 = Objective 1: Destroy the Allied Navy and Grand Cannons.
retail-mission-sov1obj2 = Objective 2: Destroy Pill Boxes around Time Machine to capture it.
retail-mission-sov1obj2a = Destroy the Pill Boxes surrounding the Time Machine.
retail-mission-sov1obj3 = Objective 3: Capture 4 Power Plants to Power Time Machine.
retail-mission-sov1obj4 = Objective 4: Take Control of Soviet Base and use it to Destroy the Psychic Dominator.
retail-mission-sov1obj5 = Objective: Defend the Time Machine until it can be reactivated.
retail-mission-sov1obj6 = Find the Soviet Base.
retail-mission-sov1obj7 = Destroy the Psychic Dominator.
retail-mission-sov2obj1 = Objective 1: Destroy the outposts guarding the German border.
retail-mission-sov2obj2 = Objective 2: Destroy Einstein's Lab and Chronosphere.
retail-mission-sov3obj1 = Objective 1: Destroy the Psychic Beacon.
retail-mission-sov3obj2 = Objective 2: Destroy the Psychic Dominator.
retail-mission-sov3obj3 = Objective 3: Finish off Yuri's forces.
retail-mission-sov5obj1 = Objective 1: Pick a landing zone and construct a base.
retail-mission-sov5obj2 = Objective 2: Locate and destroy Yuri's Submarine Pen.
retail-mission-sov5obj3 = Objective 3: Finish off all remaining Yuri land forces.
retail-mission-sovbeacon = Hint: Neutralize the Psychic Beacon controlling the Soviet Base and they will rally to your side against Yuri.
retail-mission-stopyuri = Objective: Destroy all Yuri forces
retail-mission-takeromanov = Objective: Take Romanov to the airport where he can be transported away safely
retail-mission-tmetimer = Time Machine Recharged in:
retail-mission-tranhint = Hint: Build Amphibious Transports
retail-mission-warnarmd = WARNING - The Psychic Dominator is Armed!!!
retail-mission-warnsnpe = WARNING - Sniper detected!
retail-mission-warnstct = WARNING - Critical structure. Do not destroy!!!
retail-mission-wrnambsh = WARNING - Possible Ambush Ahead!
retail-mission-ygotpowr = Yuri captured a Power Plant!
retail-mission-yuribase = Destroy Yuri’s remaining buildings.
retail-mission-yurihovr = Yuri Hover Transports approaching!
retail-mission-yuripowr = Yuri is trying to capture the Power Plants!
retail-mission-yuritimer = Yuri Forces Arriving In:

campaign-guidance-scripted-progress = Scripted deployment ({ $seconds }s): commands and construction are temporarily locked. Next: { $task }

campaign-guidance-incomplete = Some mission events are not supported yet; progression may stall. Current instruction: { $task }

campaign-guidance-garrison = Garrison suitable civilian buildings with infantry to strengthen your defenses.
campaign-guidance-lunar-east = Advance east with your available forces; protect the units already under your command.
retail-mission-yrlunareast = { campaign-guidance-lunar-east }

campaign-guidance-restore-power = Increase your power supply to bring base systems back online.

ai-desktop-create = Create copy
ai-desktop-default = Set as default
advanced-desktop-resources = Import and manage game files and maps
ai-desktop-edit = Edit / rename
ai-desktop-delete = Delete preset

retail-mission-yrtimetravel = Power is online. Keep an IFV near the Time Machine for air defense while it activates.
retail-mission-yrdefendtimemachine = Defend the Time Machine. Keep anti-air units nearby to intercept Soviet airships. Tanya will arrive after the attackers are defeated.
retail-mission-yrdefendtimemachinearmor = Soviet tanks are attacking. Intercept them before they reach the Time Machine and keep anti-air units nearby.

crate-rate = Crates
    .label = Crate spawn rate
    .description = Controls automatic crate spawning. Off still allows purchasing crates. The Crates switch disables both.
    .off = Off
    .slow = Slow (0.5×)
    .normal = Normal (1×)
    .fast = Fast (2×)
    .very-fast = Very fast (4×)
crate-rewards = Crate rewards
    .description = Allowed rewards for natural and purchased crates. Disabling every type prevents new crates and purchases.
    .cash = Crates: cash
    .unit = Crates: vehicles
    .veteran = Crates: veterancy
    .firepower = Crates: firepower
    .armor = Crates: armor
    .speed = Crates: speed
    .heal = Crates: full repair
    .reveal = Crates: reveal map
    .superweapon = Crates: superweapon charge
button-command-bar-buy-crate = Buy crate
    .label = Crate
    .tooltip = Buy supply crate · $500
    .tooltipdesc = Places a wooden supply crate on clear ground near your construction yard. Move a unit over it to collect. Failed purchases cost nothing.
crate-purchase-no-funds = You need $500 to buy a crate.
crate-purchase-no-base = Deploy a construction yard before buying crates.
crate-purchase-no-space = No free ground near your construction yard. Clear some space and try again.
crate-purchase-unavailable = Crate purchases are unavailable with the current match settings.

crate-reward-picker = Crate rewards
    .label = Crate contents
    .description = Select allowed rewards. Highlighted tiles are enabled; tap again to disable. Tap outside to close.
    .all = All rewards
    .none = None
    .count = { $count } types enabled
    .cash = Cash
    .unit = Vehicles
    .veteran = Veterancy
    .firepower = Firepower
    .armor = Armor
    .speed = Speed
    .heal = Full repair
    .reveal = Reveal map
    .superweapon = Superweapon charge

crate-purchase-option = Equipment crates
    .label = Buy equipment crates
    .description = Add a $500 equipment crate purchase button to the defenses list.
equipment-crate-purchase = Equipment crate
    .name = Equipment crate
    .description = Instantly purchase one crate for $500 near your base. Does not occupy the construction queue.

    .caption = Crate

campaign-reinforcements-arrived = Reinforcements have arrived.

lobby-poster-mods = Mod library
lobby-poster-base-game = Base game
lobby-poster-import-mod = Import Mod…
lobby-poster-manage-import-mod = Manage / import Mods…
lobby-poster-loading = Loading battlefield…

label-mode-not-open = Not available yet
button-mode-not-open-ok = OK

match-results-title = Match results
match-results-live = Your battle statistics
match-results-won = Victory
match-results-lost = Defeat
match-results-playing = In progress
match-results-formula = Points are accumulated combat points for this match. Only your own statistics are shown until the match ends.
match-results-details = Units destroyed: { $units } · Buildings destroyed: { $buildings }
    Units lost: { $lostUnits } · Buildings lost: { $lostBuildings }
    Enemy value destroyed: { $destroyed } · Own value lost: { $lost }
    Income: { $earned } · Expenditure: { $spent }
match-results-tab = Battle record

match-chart-score = Match points
match-chart-destroyed = Enemy value destroyed
match-chart-lost = Own value lost
match-chart-earned = Income
match-chart-spent = Expenditure

lobby-poster-player-count = { $count } players

label-menu-theme = Interface theme
label-menu-theme-soviet = Steel Front
label-menu-theme-classic = Classic Soviet
label-menu-theme-tactical = Tactical Rounded

label-container-client-version = Version

label-nukehour-directconnect-port = Port

lobby-poster-mod-downloading = Downloading
lobby-poster-mod-download = Download Mod
lobby-poster-mod-syncing = Syncing Mod…

label-gamesave-browser-switch-classic = Switch to Yuri’s Revenge in the launcher to see your saves.
label-gamesave-browser-switch-expanded = Switch to NukeHour MOD in the launcher to see your saves.
label-gamesave-browser-switch-mod = Enable the external mod you used when saving.
label-gamesave-browser-inaccessible = Cannot read saves. Check access and try again.
notification-save-invalid-name = Use a shorter save name without slashes.

label-gamesave-browser-empty = No saved games yet.

label-gamesave-browser-filename = Save name
label-gamesave-gallery-load = Load saved game
button-gamesave-gallery-load = Load

label-gamesave-browser-new = New Save

label-gamesave-browser-select = Select a save to view details.

label-gamesave-browser-preview-unavailable = Map preview unavailable

label-gamesave-browser-search = Search saves…

label-gamesave-browser-no-matches = No saves match your search.

# Live transport/admission stages; never a simulated percentage.
label-connection-step-0-complete = ✓ Connect to server
label-connection-step-0-active = ● Connect to server
label-connection-step-0-waiting = ○ Connect to server
label-connection-step-1-complete = ✓ Check version
label-connection-step-1-active = ● Check version
label-connection-step-1-waiting = ○ Check version
label-connection-step-2-complete = ✓ Join room
label-connection-step-2-active = ● Join room
label-connection-step-2-waiting = ○ Join room

lobby-poster-apply-mod = Apply Mod

# Room Mod transfer stages
room-mod-waiting-download = Waiting for the room to share the Mod…
room-mod-verifying = Verifying Mod and game resources…
room-mod-ready = Resources ready. Waiting for other players…
room-mod-missing = This room requires a Mod. Select Download Mod to get it.
room-mod-waiting-switch = Waiting for the room to finish switching Mods…
room-mod-sharing = Preparing Mod for sharing…
room-mod-syncing = Syncing room…
room-mod-installing = Verifying and installing Mod…

reconnect-panel-title = Reconnecting
reconnect-panel-help = Your place in the match is preserved. Play resumes automatically when the connection is restored.

notification-reconnect-synchronization-failed = Unable to restore the match state. Please reconnect to the room.

label-ranked-account-title = Ranked Account
label-ranked-guide-title = Season Rankings
label-ranked-guide-intro = Find ranked opponents and track your position on the season leaderboard.
label-ranked-guide-rules-title = Before You Queue
label-ranked-guide-rules = Both players must accept. Use compatible game versions and imported resources.

label-ranked-recovery-title = Recovery codes

button-ranked-recover = Recover account
button-ranked-recover-next = Next
button-ranked-recover-submit = Reset password
label-ranked-recover-title = Recover account
label-ranked-recover-code = Recovery code
label-ranked-recover-hint = Enter your username and an unused recovery code, then choose a new password.
label-ranked-error-recovery-code = Enter a valid recovery code (8–64 characters).
label-ranked-recover-success = Password updated. Sign in with your new password.
label-ranked-error-recovery-rejected = The username or recovery code is invalid or the code has already been used.
label-ranked-recover-password-hint = Choose a new password (12–128 characters). The recovery code can only be used once.

label-room-password-title = Room Password
label-room-password-name = Room:

map-transfer-title = Map download
map-transfer-unknown = Room map
map-transfer-source = From host: { $host }
map-transfer-description = Downloading the map needed for this room.
map-transfer-failed = Download failed. Retry or return to the room.
map-transfer-step-0 = Download map
map-transfer-step-1 = Verify map
map-transfer-step-2 = Prepare resources
map-transfer-waiting = Waiting
map-transfer-error = Failed
map-transfer-connected = Your room connection stays active during download and verification.
map-transfer-cancel = Cancel download
map-transfer-retry = Retry download
map-transfer-back = Return to room

dialog-quit-title = Exit game
dialog-quit-prompt = Are you sure you want to exit the game?

lobby-config-title = Player configuration
lobby-config-country = Country / Faction
lobby-config-spawn = Spawn
lobby-config-current = Current setup
lobby-config-done = Done
lobby-config-unavailable = Option occupied or locked

lobby-poster-computer = Computer

touch-grid-pan-speed = Pan speed
touch-grid-joystick-speed = Joystick speed
touch-grid-size = Joystick size
touch-grid-production = Build bar
touch-grid-pan-x = Invert pan X
touch-grid-pan-y = Invert pan Y
touch-grid-joystick-x = Invert stick X
touch-grid-joystick-y = Invert stick Y

touch-grid-mode-Automatic = Auto
touch-grid-mode-LargeSingleColumn = Large
touch-grid-mode-DoubleColumn = 2 columns
touch-grid-mode-CompactThreeColumns = 3 columns

lobby-config-difficulty = AI difficulty
lobby-poster-ai-count = AI players  { $count }

lobby-poster-send = Send

checkbox-ai-repair-bridges =
    .label = AI repairs bridges
    .description = Choose how often AI engineers check for damaged bridges.

checkbox-airborne-radiation =
    .label = Radiation affects airborne units
    .description = Aircraft in flight take damage above irradiated ground.
checkbox-nuclear-ore-damage =
    .label = Nuclear blasts destroy ore
    .description = Nuclear blasts remove ore and gems within the blast area.

label-ranked-proposal-countdown = Accept within { $seconds } s.
label-ranked-proposal-opponent-countdown = { $opponent } · Accept within { $seconds } s.
label-ranked-leaderboard-no-season = No ranked season is available.
button-ranked-leaderboard-retry = Retry

button-gamesave-share = Share
notification-save-share-failed = Could not share this save. Check that it is still available and that your device has free space.
button-gamesave-manage = Manage
button-gamesave-done = Done

button-gamesave-previous-page = ‹
    .tooltip = Previous page
button-gamesave-next-page = ›
    .tooltip = Next page

checkbox-debug-panel-mark-enemy-units = Mark Enemy Units

campaign-faction-allies = Allies
campaign-faction-soviets = Soviets
campaign-faction-yuri = Yuri
campaign-faction-empty = No campaign files found for this faction. Import game resources or campaign maps in the launcher.

campaign-yuri-empty = The original game has no Yuri-faction campaign. Import a custom Yuri campaign to play here. Official Yuri’s Revenge missions are under Allies and Soviets.
campaign-yuri-title = Yuri Campaign
campaign-other-missions = Other Missions


button-tactical-move = Move
button-tactical-attack = Attack
button-tactical-close = Close
label-tactical-offline = Radar unavailable

label-touch-handed-mode = Control layout
option-handed-right = Right-handed
option-handed-left = Left-handed

bridge-repair-auto = Automatic
bridge-repair-disabled = Never repair
bridge-repair-five = Every 5 minutes
bridge-repair-ten = Every 10 minutes

loadscreen-map-initialization-notice = Maps are initialized on first import. Later launches reuse the prepared maps.

map-favorites-folder = Favorites
map-favorite-add = Add favorite
map-favorite-remove = Remove favorite

map-search-label = Search

label-save-completed = Saved successfully

button-gamesave-return-game = Return to game
button-gamesave-leave-game = Leave game

button-gamesave-search-apply = Search

label-settings-interface-style = Interface style

button-mouse-settings-compact = Mouse settings

ai-picker-title = Choose difficulty
ai-picker-slot-open = Leave this slot open for a player to join.
ai-picker-slot-closed = Close this slot to players and AI.
ai-picker-map-bot = This AI uses the behavior defined by the map.
ai-picker-intro-beginner = Slow attack preparation gives you time to learn base building and command. Develop your economy and organize a defense at a relaxed pace.
ai-picker-intro-easy = A slower attack rhythm leaves room to practice unit combinations. Expand steadily and learn when to defend or counterattack.
ai-picker-intro-normal = Standard economy and production support a balanced pace. Scout your opponent and combine units to create opportunities.
ai-picker-intro-hard = Attack forces form more often as the match progresses. Keep scouting and reinforcing to withstand successive assaults.
ai-picker-intro-brutal = Improved mining and production support frequent attacks. Later waves form faster, demanding expansion and sustained defense.
ai-picker-intro-expert = Stronger economy and production support faster attack preparation. Unit damage is increased by 20%, making careful reinforcement essential.
ai-picker-intro-master = Fast production and frequent attack forces maintain pressure. Unit damage is increased by 30%, demanding efficient economy and coordinated forces.
ai-picker-intro-nightmare = Double mining and production speed are backed by passive income. Unit damage is increased by 50%, with faster attack preparation later in the match.
ai-picker-intro-custom = Uses your saved economy, production and combat settings. The base difficulty supplies additional bonuses alongside your configuration.
ai-picker-characteristics = { $style }
    Base attack interval  { $interval } s
    Target force  { $wave } units · Expansion  { $expansion }/4
    Mining income  { $income }% · Production speed  { $speed }%
    Damage  { $damage }% · Passive income  { $passive }/s
ai-picker-pressure = Attack intervals drop to 75% after 5 minutes and 50% after 15 minutes. Actual attacks depend on available forces.

button-mapchooser-previous = Previous
button-mapchooser-next = Next

ai-picker-stat-damage = Damage +{ $value }%
ai-picker-stat-production = Production time { $value }%
ai-picker-stat-passive = Income { $value }/sec
ai-picker-stat-interval = Attack interval { $value }s
ai-picker-stat-wave = Target wave { $value }
ai-picker-stat-speed = Production speed { $value }%

lobby-config-close-slot = Close slot

map-preview-detail-loading = Rendering terrain…
map-preview-detail-unavailable = Detailed terrain unavailable. Check imported game resources.

map-deployment-title = Map deployment
map-deployment-random = Random
map-deployment-edit = Tap a point or drag a player
map-deployment-view = View player positions

map-deployment-position = Spawn { $position }

map-deployment-drop = Release to place at { $position }
map-deployment-drop-invalid = Drop on an available position

map-deployment-player = Player
map-deployment-confirm = Confirm
map-deployment-team = Team { $team }

map-browser-all = All
map-browser-use = Use this map
map-browser-result-count = { $count } maps
map-browser-search-hint = Search map / initials
map-browser-player-count = { $count }P

map-browser-favorites = Favorites

map-browser-previous-page = Previous page
map-browser-next-page = Next page
map-category-land = Land maps

lobby-config-color-0 = Red
lobby-config-color-1 = Gold
lobby-config-color-2 = Yellow
lobby-config-color-3 = Green
lobby-config-color-4 = Cyan
lobby-config-color-5 = Blue
lobby-config-color-6 = Purple
lobby-config-color-7 = Pink
lobby-config-color-8 = Light red

match-options-title = Match Options
match-options-category-0 = General
match-options-category-1 = Combat Rules
match-options-category-2 = Resources
match-options-category-3 = AI Behavior
match-options-category-4 = Special Rules
match-options-back = Back to Room
match-options-reset = Reset Defaults
match-options-peace = Peace Time
match-options-off = Off
match-options-minutes = { $minutes } min
match-options-custom = Custom
match-options-peace-custom = Enter a whole number of minutes from 1 to 60
match-options-peace-countdown = Peace { $time }
match-options-peace-ended = Peace time has ended. Combat is now enabled.

match-options-label-production-duration = Build time

match-options-label-superweapon-bans = Weapon bans

match-options-label-population-player = Units per player

menu-ingame-title = Game Menu

ingame-nav-lobbbyoptions = Match options
ingame-nav-settings = Game settings
ingame-nav-debug = Debug mode
ingame-nav-objectives = Battle scores
ingame-nav-map = Mission briefing
ingame-nav-chat = Chat messages

ingame-menu-more = More
ingame-menu-cancel = Cancel

ingame-table-player = Player
ingame-table-kills = Kills
ingame-table-losses = Losses
ingame-table-income = Income
ingame-table-score = Score
ingame-current-mission = Current mission
ingame-mission-goals = Objectives
ingame-chat-send = Send
