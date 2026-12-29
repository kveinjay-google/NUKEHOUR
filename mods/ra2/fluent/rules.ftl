## Player
options-tech-level =
    .infantry-only = Infantry Only
    .low = Low
    .medium = Medium
    .unrestricted = Unrestricted

checkbox-redeployable-mcvs =
    .label = Redeployable MCVs
    .description = Allow undeploying Construction Yard

## World
options-starting-units =
    .mcv-only = MCV Only
    .light = Light
    .medium = Medium
    .heavy = Heavy

## ai.yaml
actor-player-modularbot-testai-name = Test AI
bot-campaign-ai =
    .name = Campaign AI

## aircraft.yaml
actor-shad =
    .name = Night Hawk
    .description =
    Infantry Transport Helicopter
    Undetectable by radar.
      Strong vs Infantry
      Weak vs Vehicles, Aircraft

actor-shadhusk-name = Night Hawk
actor-zep-name = Kirov Airship
actor-zephusk-name = Kirov Airship

actor-orca =
    .name = Harrier
    .description =
    Fast assault fighter
      Strong vs Buildings, Vehicles
      Weak vs Infantry, Aircraft

actor-orcahusk-name = Harrier
actor-beag-name = Black Eagle
actor-beaghusk-name = Black Eagle
actor-pdplane-name = Cargo Plane
actor-pdplanehusk-name = Cargo Plane
actor-hornet-name = Hornet
actor-hornethusk-name = Hornet
actor-asw-name = Osprey
actor-spyp-name = Spy Plane
actor-bpln-name = MiG
actor-bplnhusk-name = MiG

actor-aswhusk =
    .name = Osprey
    .norow--name = Osprey

## allied-infantry.yaml
actor-engineer =
    .description =
    Captures enemy structures.
      Unarmed
    .name = Engineer

actor-dog =
    .description =
    Anti-infantry unit.
    Can detect cloaked units and spies.
      Strong vs Infantry
      Weak vs Vehicles, Aircraft
    .name = Attack Dog

actor-e1 =
    .description =
    General-purpose infantry.
      Strong vs Infantry
      Weak vs Vehicles, Aircraft
    .name = G.I.

actor-snipe =
    .name = Sniper
    .description =
    Special anti-infantry unit.
      Strong vs Infantry
      Weak vs Vehicles, Aircraft

actor-spy =
    .description =
    Infiltrates enemy structures for intel or
    sabotage. Exact effect depends on the
    building infiltrated.
      Unarmed
    Special Ability: Disguises
    .disguisetooltip-name = Spy
    .disguisetooltip-generic-name = Soldier

actor-ghost =
    .description =
    Elite commando infantry, armed with
    a sub machine gun and C4.
      Strong vs Infantry, Buildings
      Weak vs Vehicles, Aircraft
    Special Ability: Destroy Building with C4
    .name = Navy SEAL

actor-ccomand =
    .description =
    Elite commando infantry, armed with
    a sub machine gun and C4.
      Strong vs Infantry, Buildings
      Weak vs Vehicles, Aircraft
    Special Ability: Destroy Building with C4
    .name = Chrono Commando

actor-ptroop =
    .description =
    Psychic infantry. Can mind control enemy units.
      Strong vs Infantry, Vehicles, Buildings
      Weak vs Dogs, Terror Drones, Aircraft
    Special Ability: Destroy Building with C4
    .name = Psi Commando

actor-tany =
    .description =
    Elite commando infantry, armed with
    dual pistols and C4.
      Strong vs Infantry, Buildings
      Weak vs Aircraft
    C4 destroys buildings and ships.
    RA2: Cannot demolish tanks. YR: Can demolish tanks.

    Maximum 1 can be trained.
    A cloning vat can produce one additional clone.
    .name = Tanya

dropdown-ra2-game-rules =
    .label = Tanya Rules
    .description = RA2 or Yuri's Revenge Tanya demolition rules. Base-only imports use RA2; importing both Yuri's Revenge archives unlocks this choice. The host selects one rule for all players.
    .original = Red Alert 2
    .yuri = Yuri's Revenge

actor-jumpjet =
    .description =
    Airborne soldier.
      Strong vs Infantry, Aircraft
      Weak vs Vehicles
    .name = Rocketeer

actor-jumpjet-husk-name = Rocketeer

actor-cleg =
    .name = Chrono Legionnaire
    .description =
    High-tech soldier.
     Strong vs Infantry, Vehicles
     Weak vs Aircraft

## allied-naval.yaml
actor-lcrf =
    .description =
    General-purpose naval transport.
    Can carry infantry and vehicles.
      Unarmed
    .name = Amphibious Transport

actor-dest =
    .description =
    Allied Main Battle Ship armed with cannons and
     an Osprey helicopter.
    Can detect submarines and sea animals.
      Strong vs Naval units
      Weak vs Ground units, Aircraft
    .name = Destroyer

actor-aegis =
    .description =
    Anti-Air naval unit.
      Strong vs Aircraft
      Grounds units, Ships
    .name = Aegis Cruiser

actor-dlph =
    .description =
    Trained dolphin
    armed with sonic beams.
      Strong vs Ships
    .name = Dolphin

actor-carrier =
    .description =
    Aircraft carrier ship.
      Strong vs Tanks, Structures
      Weak vs Infantry
    .name = Aircraft Carrier

## allied-structures.yaml
actor-gacnst =
    .description = Builds base structures.
    .name = Construction Yard

actor-gapowr =
    .description = Provides power for other structures.
    .name = Power Plant

actor-gapile =
    .description = Trains infantry.
    .name = Barracks

actor-garefn =
    .description = Processes ore into credits.
    .name = Ore Refinery

actor-gaairc =
    .description =
    Provides radar
    Supports 4 aircraft.
    .name = Airforce Command Headquarters

actor-amradr =
    .name = American Airforce Command Headquarters
    .paratrooperspower-paratroopers-name = American Paratroopers
    .paratrooperspower-paratroopers-description =
    A Cargo Plane drops thirteen GIs
    anywhere on the map.

actor-gaweap =
    .description = Produces vehicles.
    .name = War Factory

actor-gayard =
    .name = Naval Yard
    .description =
    Produces and repairs ships,
    submarines, transports, and other naval units.

actor-gadept =
    .description = Repairs vehicles and removes Terror Drones (for a price).
    .name = Service Depot

actor-garobo =
    .description = Keeps Robot Tanks active while the structure has power.
    .name = Robot Control Center

actor-gatech =
    .description = Allows deployment of advanced units.
    .name = Battle Lab

actor-gawall =
    .description =
    Light wall.
    Crushable by vehicles.
    .name = Allied Wall

actor-gapill =
    .description = Automated anti-infantry defense.
    .name = Pill Box

actor-nasam =
    .description = Automated anti-aircraft defense.
    .name = Patriot Missile System

actor-gtgcan =
    .description = Automated, long ranged anti-ground defense.
    .name = Grand Cannon

actor-gaorep =
    .description = Refines all forms of income by 25%.
    .name = Ore Purifier

actor-gaspysat =
    .description = Reveals the entire battlefield.
    .name = Spy Satellite Uplink

actor-gagap =
    .name = Gap Generator
    .description =
    Obscures the enemy's view with shroud.
    Requires power to operate.

actor-gaweat =
    .description = Play God with deadly weather!
    .name = Weather Controller
    .weathercontrolsupportpower-lightningstorm-name = Weather Storm
    .weathercontrolsupportpower-lightningstorm-description = Control the weather to destroy enemy forces.

script-chronowarp-name = Chrono Warp

actor-gacsph =
    .description = Allows teleporting units in a 3x3 array.
    .name = Chronosphere
    .chronoshiftpower-chronoshift-name = Chronosphere
    .chronoshiftpower-chronoshift-description =
    Teleports a group of units across
    the map.

actor-atesla =
    .description =
    Advanced base defense.
    Requires power to operate.
      Strong vs Infantry, Vehicles
      Weak vs Aircraft
    .name = Prism Tower

actor-power-name = Power Plant
actor-refinery-name = Ore Refinery
actor-barracks-name = Infantry Production
actor-radar-name = Radar
actor-repairpad-name = Service Depot

## allied-vehicles.yaml
actor-amcv =
    .description = Deploys into a Construction Yard.
    .name = Mobile Construction Vehicle

actor-cmin =
    .description =
    Gathers Ore.
      Unarmed
    Special ability: Can teleport to own refineries
    .name = Chrono Miner

actor-mtnk =
    .name = Grizzly Battle Tank
    .description =
    Allied Main Battle Tank.
      Strong vs Vehicles, Ships
      Weak vs Infantry, Aircraft

actor-tnkd =
    .name = Tank Destroyer
    .description =
    Special anti-armor unit.
      Strong vs Vehicles, Ships
      Weak vs Infantry, Aircraft

actor-fv =
    .name = Infantry Fighting Vehicle
    .description =
    Multi-Purpose Vehicle.
    Without passenger:
      Strong vs Infantry, Aircraft
      Weak vs Vehicles, Ships
    Special Ability: Armament depends on passenger.

actor-robo =
    .name = Robot Tank
    .description =
    Fast amphibious combat vehicle.
      Strong vs Vehicles, Ships
      Weak without a powered Robot Control Center

actor-bfrt =
    .name = Battle Fortress
    .description =
    Heavy assault transport.
      Carries five infantry
      Passengers can fire from inside

actor-sref =
    .description =
    Fires deadly beams of light.
      Strong vs Infantry, Vehicles
      Weak vs Aircraft
    .name = Prism Tank

actor-mgtk =
    .description =
    As tree disguised tank.
      Strong vs Infantry, Vehicles
      Weak vs Aircraft
    .name = Mirage Tank
    .miragetooltip-tree-name = Mirage Tank
    .miragetooltip-tree-generic-name = Tree

## animals.yaml
actor-cow-name = Cow
actor-all-name = Alligator
actor-polarb-name = Polar Bear
actor-josh-name = Monkey

## bridges.yaml
actor-cabhut-name = Bridge Repair Hut
meta-lowbridgeramp-name = Wooden Bridge
actor-lobrdb-a-name = Concrete Bridge
actor-lobrdb-a-d-name = Dead Bridge
actor-lobrdb-b-name = Concrete Bridge
actor-lobrdb-b-d-name = Dead Bridge
actor-lobrdb-r-se-name = Bridge Ramp
actor-lobrdb-r-nw-name = Bridge Ramp
actor-lobrdb-r-ne-name = Bridge Ramp
actor-lobrdb-r-sw-name = Bridge Ramp
actor-lobrdg-a-d-name = Dead Bridge
actor-lobrdg-b-d-name = Dead Bridge
actor-lobrdg-r-se-name = Bridge Ramp
actor-lobrdg-r-nw-name = Bridge Ramp
actor-lobrdg-r-ne-name = Bridge Ramp
actor-lobrdg-r-sw-name = Bridge Ramp
meta-elevatedbridgeplaceholder-name = Concrete Bridge
actor-bridgb1-name = Wooden Bridge
actor-bridgb2-name = Wooden Bridge

## civilian-naval.yaml
actor-tug-name = Tug Boat
actor-cruise-name = Cruise Ship
actor-cdest-name = Coast Guard Boat

## civilian-props.yaml
actor-camisc01-name = Barrels
actor-camisc02-name = Barrel
actor-camisc03-name = Dumpster
actor-camisc04-name = Mailbox
actor-camisc05-name = Pipes
actor-camisc06-name = V3 Ammunition
actor-camsc11-name = Tires
actor-camsc12-name = Practice Target
actor-camsc13-name = Derelict Tank
actor-ammocrat-name = Ammo Crates
actor-camsc01-name = Hot Dog Stand
actor-camsc02-name = Beach Umbrellas
actor-camsc03-name = Beach Umbrellas
actor-camsc04-name = Beach Towels
actor-camsc05-name = Beach Towels
actor-camsc06-name = Camp Fire
actor-caeuro05-name = Statue
actor-capark01-name = Park Bench
actor-capark02-name = Swing Set
actor-capark03-name = Merry Go Round
actor-castrt01-name = Traffic Light
actor-castrt02-name = Traffic Light
actor-castrt03-name = Traffic Light
actor-castrt04-name = Traffic Light
actor-castrt05-name = Bus Stop
actor-camov01-name = Drive In Movie Screen
actor-camov02-name = Drive In Movie Concession Stand
actor-pole01-name = Utility Pole
actor-pole02-name = Utility Pole
actor-hdstn01-name = AlringtonStones
actor-spkr01-name = Drive-In Speaker
actor-cakrmw-name = Kremlin Walls
actor-gagate-a-name = Guard Border Crossing

## civilian-structures.yaml
actor-cafncb-name = Black Fence
actor-cafncw-name = White Fence
actor-gasand-name = Sandbags
actor-cafncp-name = Prison Camp Fence
actor-cawt01-name = Water Tower
actor-cats01-name = Twin Silos
actor-cabarn02-name = Barn
actor-cawash01-name = White House
actor-cawsh12-name = Washington Monument
actor-cawash14-name = Jefferson Memorial
actor-cawash15-name = Lincoln Memorial
actor-cawash16-name = Smithsonian Castle
actor-cawash17-name = Smithsonian Natural History Museum
actor-cawash18-name = White House Fountain
actor-cawash19-name = Iwo Jima Memorial
actor-canewy04-name = Statue of Liberty
actor-canewy05-name = World Trade Center
actor-canewy20-name = Warehouse
actor-canewy21-name = Warehouse
actor-caswst01-name = Southwest Building
actor-caarmy01-name = Army Tent
actor-caarmy02-name = Army Tent
actor-caarmy03-name = Army Tent
actor-caarmy04-name = Army Tent
actor-cafarm01-name = Farm
actor-cafarm02-name = Farm Silo
actor-cafarm06-name = Lighthouse
actor-causfgl-name = US Flag
actor-carufgl-name = Russian Flag
actor-cairfgl-name = Iraqi Flag
actor-capofgl-name = Polish Flag
actor-caskfgl-name = South Korean Flag
actor-calbfgl-name = Libyan Flag
actor-cafrfgl-name = French Flag
actor-cagefgl-name = German Flag
actor-cacufgl-name = Cuban Flag
actor-caukfgl-name = British Flag
actor-cacolo01-name = Air Force Academy Chapel
actor-caind01-name = Factory
actor-calab-name = Einstein's Lab
actor-cagas01-name = Gas Station
actor-galite-name = Light Post
actor-city05-name = Battersea Power Station
actor-catech01-name = Communications Center
actor-catexs02-name = Alamo
actor-capars01-name = Eiffel Tower
actor-capars07-name = Phone Booth
actor-capars10-name = Bistro
actor-capars11-name = Arc de Triumphe
actor-capars12-name = Notre Dame
actor-capars13-name = Bistro
actor-capars14-name = Bistro
actor-cafrma-name = Farmhouse
actor-cafrmb-name = Outhouse
actor-caprs03-name = Louvre
actor-cagard01-name = Guard Shack
actor-carus01-name = St. Basil's Cathedral
actor-carus02g-name = Kremlin Wall Clock Tower
actor-carus03-name = Kremlin Palace
actor-camiam04-name = Lifeguard Hut
actor-camiam08-name = Arizona Memorial
actor-camex01-name = Mayan Pyramid
actor-camex02-name = Mayan Castillo
actor-camex03-name = Mayan Minor Temple
actor-camex04-name = Mayan Large Temple
actor-camex05-name = Mayan Platfrom
actor-caeur1-name = Cottage
actor-caeur2-name = Cottage
actor-cachig04-name = Associates Center
actor-cachig05-name = Sears Tower
actor-cachig06-name = Water Tower
actor-castl05a-name = Stadium
actor-castl05b-name = Stadium
actor-castl05c-name = Stadium
actor-castl05d-name = Stadium
actor-castl05e-name = Stadium
actor-castl05f-name = Stadium
actor-castl05g-name = Stadium
actor-castl05h-name = Stadium
actor-camsc07-name = Hut
actor-camsc08-name = Hut
actor-camsc09-name = Hut
actor-camsc10-name = McBurger Kong
actor-cabunk01-name = Concrete Bunker
actor-cabunk02-name = Concrete Bunker

## civilian-vehicles.yaml
actor-bus-name = School Bus
actor-limo-name = Presidential Limousine
actor-pick-name = Pickup Truck
actor-car-name = Automobile
actor-wini-name = Recreational Vehicle
actor-propa-name = Propaganda Truck
actor-cop-name = Police Car
actor-euroc-name = European Car
actor-cona-name = Excavator
actor-trucka-name = Truck
actor-truckb-name = Truck
actor-suvb-name = Black SUV
actor-suvw-name = White SUV

actor-stang =
    .name = Mustang
    .generic-name = Sports Car

actor-ptruck-name = Pickup Truck
actor-taxi-name = Taxi

## civilians.yaml
actor-civa-name = Texan
actor-civb-name = Texan
actor-civc-name = Texan
actor-civbbp-name = Baseball Player
actor-civbfm-name = Beach Fat Male
actor-civbf-name = Beach Fat Female
actor-civbtm-name = Beach Thin Male
actor-civsfm-name = Snow Fat Male
actor-civsf-name = Snow Fat Male
actor-civstm-name = Snow Thin Male
actor-vladimir-name = Vladimir
actor-pentgen-name = Pentagon General
actor-ssrv-name = Secret Service
actor-pres-name = President

## defaults.yaml
meta-civbuilding-name = Civilian Building

meta-civilianinfantry =
    .name = Civilian
    .generic-name = Civilian

meta-civvehicle-generic-name = Civilian Vehicle
meta-husk-generic-name = Destroyed Aircraft
meta-ship-generic-name = Ship
meta-oredrill-name = Ore Drill
meta-tree-name = Tree
meta-streetsign-name = Street Sign
meta-trafficlight-name = Traffic Light
meta-streetlight-name = Street Light
meta-rock-name = Rock

meta-crate =
    .name = Crate
    .generic-name = Crate

## misc.yaml
actor-mpspawn-name = (Multiplayer Spawnpoint)
actor-waypoint-name = (Waypoint for scripted behavior)
actor-camera-name = (reveals area to owner)
actor-ingalite-name = (Invisible Light Post)
actor-neglamp-name = (Invisible Negative Light Post)
actor-inyelwlamp-name = (Invisible Yellow Light Post)
actor-inpurplamp-name = (Invisible Purple Light Post)
actor-inoranlamp-name = (Invisible Orange Light Post)
actor-ingrnlmp-name = (Invisible Green Light Post)
actor-inredlmp-name = (Invisible Red Light Post)
actor-inblulmp-name = (Invisible Blue Light Post)

## soviet-infantry.yaml
actor-e2 =
    .description =
    Cheap rifle infantry.
      Strong vs Infantry
      Weak vs Vehicles, Aircraft
    .name = Conscript

actor-flakt =
    .description =
    Anti-Air/Anti-Infantry unit.
      Strong vs Aircraft, Infantry
      Weak vs Vehicles
    .name = Flak Trooper

actor-shk =
    .description =
    Special armored unit using electricity.
      Strong vs Infantry, Light armor
      Weak vs Tanks, Aircraft
    Special ability: Charge tesla coils
    .name = Tesla Trooper

actor-terror =
    .description =
    Carries C4 charges taped to his body and kamikazes enemies
    blowing them up quickly and efficiently.
      Strong vs Ground units
      Weak vs Aircraft
    .name = Terrorist

actor-deso =
    .description =
    Carries a radiation-emitting weapon.
    Can deploy for area-of-effect damage.
      Strong vs Infantry, Light armor
      Weak vs Tanks, Aircraft
    .name = Desolator

actor-ivan =
    .description = Specialist for explosives. Can plant a Bomb on anything, even Cows.
    .name = Crazy Ivan

actor-civan =
    .description = Specialist for explosives. Can plant a Bomb on anything, even Cows. Can teleport on anywhere on the map.
    .name = Chrono Ivan

actor-yuri =
    .description =
    Psychic infantry. Can mind control enemy units.
    Can be deployed to unleash a powerful psychic wave.
      Strong vs Infantry, Vehicles
      Weak vs Terror Drones, Aircraft, Buildings
    .name = Yuri

actor-yuripr =
    .description =
    Psychic infantry. Can mind control enemy units from a great range.
    Can be deployed to unleash a powerful psychic wave.
      Strong vs Infantry, Vehicles
      Weak vs Terror Drones, Aircraft, Buildings

    Maximum 1 can be trained.
    .name = Yuri Prime

actor-boris =
    .description =
    Soviet hero armed with a powerful assault rifle.
    Sustains laser guidance for two MiGs (four when elite).
    Moving or stopping cancels the airstrike.
      Strong vs Infantry, Vehicles, Buildings
      Weak vs Aircraft

    Maximum 1 can be trained.
    .name = Boris


## soviet-naval.yaml
actor-sapc =
    .description =
    General-purpose naval transport.
    Can carry infantry and vehicles.
      Unarmed
    .name = Amphibious Transport

actor-sub =
    .description =
    Submerged anti-ship unit armed with
    torpedoes.
    Can detect other submarines and Giant Squids.
      Strong vs Ships
      Weak vs Ground units, Aircraft
    Special Ability: Submerge
    .name = Typhoon Attack Sub

actor-hyd =
    .description =
    Anti-Air/Anti-Infantry naval unit.
      Strong vs Aircraft, Infantry
      Weak vs Vehicles, Naval Units
    .name = Sea Scorpion

actor-sqd =
    .description =
    Ocean creature
    punches enemies in close combat.
      Strong vs Ships
    .name = Giant Squid

## soviet-structures.yaml
actor-nacnst =
    .description = Allows construction of base structures.
    .name = Construction Yard

actor-napowr =
    .description = Provides power for other structures.
    .name = Tesla Reactor

actor-nahand =
    .description = Produces infantry.
    .name = Barracks

actor-narefn =
    .description = Processes ore into credits.
    .name = Ore Refinery

actor-naradr =
    .description = Provides radar.
    .name = Radar Tower
    .spy-plane-name = Spy Plane
    .spy-plane-description = Calls in a flyover to reveal unexplored terrain along its flight path.

actor-naweap =
    .description = Produces vehicles.
    .name = War Factory

actor-nayard =
    .name = Naval Yard
    .description =
    Produces and repairs ships,
    submarines, transports, and other naval units.

actor-nadept =
    .description = Repairs vehicles and removes Terror Drones (for a price).
    .name = Service Depot

actor-nanrct =
    .description = Provides power for other structures.
    .name = Nuclear Reactor

actor-natech =
    .description = Allows deployment of advanced units.
    .name = Battle Lab

actor-naclon =
    .description = Clones most trained infantry.
    .name = Cloning Vats

actor-napsyb-name = Psychic Beacon
actor-napsis =
    .description = Detects enemy units and strikepoints
    .name = Psychic Sensor

actor-nairon =
    .description =
    Grants invulnerability to armored units.
    Fries fleshy units.
    .name = Iron Curtain Device
    .grantexternalconditionpower-ironcurtain-name = Iron Curtain
    .grantexternalconditionpower-ironcurtain-description =
    Makes a group of units invulnerable
    for 20 seconds.

actor-namisl =
    .description =
    Provides an atomic bomb.
    Requires power to operate.
      Special Ability: Atom Bomb
    Maximum 1 can be built.
    .name = Nuclear Missile Silo
    .nukepower-name = Nuclear Missile
    .nukepower-description =
    Launches a devastating atomic bomb
    at a target location.

actor-nawall =
    .description =
    Light wall.
    Crushable by vehicles.
    .name = Soviet Wall

actor-naflak =
    .description = Automated anti-aircraft defense.
    .name = Flak Cannon

actor-nabnkr =
    .description =
    Soviet infantry defense with five firing ports.
    Infantry can enter and fire from inside.
    .name = Battle Bunker

actor-tesla =
    .description =
    Advanced base defense.
    Requires power to operate.
      Strong vs Infantry, Vehicles
      Weak vs Aircraft
    .name = Tesla Coil

actor-nalasr =
    .description = Automated anti-infantry defense.
    .name = Sentry Gun

## soviet-vehicles.yaml
actor-smcv =
    .description = Deploys into a Construction Yard.
    .name = Mobile Construction Vehicle

actor-harv =
    .description =
    Gathers Ore.
      Strong vs Infantry
      Weak vs Vehicles, Aircraft
    .name = War Miner

actor-dron =
    .name = Terror Drone
    .description =
    Strong vs Infantry, Vehicles
      Weak vs Aircraft

actor-htk =
    .name = Flak Track
    .description =
    Infantry Transport and Anti-Air/Anti-Infantry vehicle.
      Strong vs Aircraft, Infantry
      Weak vs Vehicles

actor-htnk =
    .name = Rhino Heavy Tank
    .description =
    Soviet Main Battle Tank.
      Strong vs Vehicles
      Weak vs Infantry, Aircraft

actor-apoc =
    .name = Apocalypse Tank
    .description =
    Soviet Advanced Battle Tank with Double Barrel
    and Anti-Aircraft Missile Launcher.
      Strong vs Vehicles, Aircraft
      Weak vs Infantry

actor-ttnk =
    .name = Tesla Tank
    .description =
    Russian special tank armed with dual small Tesla Coils.
      Strong vs Vehicles, Infantry
      Weak vs Aircraft

actor-dtruck =
    .description = Demolition Truck, actively armed with nuclear explosives.
    .name = Demolition Truck

## tech-structures.yaml
actor-caoild-name = Tech Oil Derrick

actor-caairp =
    .name = Tech Airport
    .paratrooperspower-allies-name = Allied Paratroopers
    .paratrooperspower-allies-description =
    A Cargo Plane drops eleven GIs
    anywhere on the map.
    .paratrooperspower-soviets-name = Soviet Paratroopers
    .paratrooperspower-soviets-description =
    A Cargo Plane drops fourteen conscripts
    anywhere on the map.

actor-cahosp-name = Civilian Hospital
actor-cathosp-name = Tech Hospital
actor-caoutp-name = Tech Outpost

## world.yaml
meta-baseworld =
    .faction-random-name = Random
    .faction-random-description =
    Random Country
    A random country will be chosen when the game starts.
    .faction-allies-name = Random Allies
    .faction-allies-description =
    Random Allied Country
    A random Allied country will be chosen when the game starts.
    .faction-soviets-name = Random Soviets
    .faction-soviets-description =
    Random Soviet Country
    A random Soviet country will be chosen when the game starts.
    .faction-yuri-name = Yuri
    .faction-yuri-description =
    Yuri Forces
    .faction-1-name = America
    .faction-1-description =
    America
    Special Ability: Paratroopers
    .faction-2-name = Germany
    .faction-2-description =
    Germany
    Special Vehicle: Tank Destroyer
    .faction-3-name = England
    .faction-3-description =
    England
    Special Infantry: Sniper
    .faction-4-name = France
    .faction-4-description =
    France
    Special Building: Grand Cannon
    .faction-5-name = Korea
    .faction-5-description =
    Korea
    Special Aircraft: Black Eagle
    .faction-6-name = Cuba
    .faction-6-description =
    Cuba
    Special Infantry: Terrorist
    .faction-7-name = Libya
    .faction-7-description =
    Libya
    Special Vehicle: Demolition Truck
    .faction-8-name = Iraq
    .faction-8-description =
    Iraq
    Special Infantry: Desolator
    .faction-9-name = Soviets
    .faction-9-description =
    Soviets
    Special Vehicle: Tesla Tank
actor-v3 =
    .name = V3 Rocket Launcher
    .description =
    Soviet long-range artillery vehicle.
    Launches a large ballistic rocket that can
    be shot down by anti-air weapons.
      Strong vs Buildings, Defenses
      Weak vs Vehicles, Aircraft

actor-v3rocket =
    .name = V3 Rocket

actor-dred =
    .name = Dreadnought
    .description =
    Soviet heavy bombardment ship.
    Launches two large ballistic missiles that can
    be shot down by anti-air weapons.
      Strong vs Buildings, Defenses
      Weak vs Ships, Aircraft

actor-dmisl =
    .name = Dreadnought Missile

resource-minerals = Valuable Minerals

actor-yacnst =
    .name = Construction Yard
    .description = Allows construction of Yuri base structures.

actor-yapowr =
    .name = Bio Reactor
    .description =
    Provides power for other structures.
    Garrison up to five infantry to add 100 power each.
    Power output scales with health.

actor-yabrck =
    .name = Barracks
    .description = Trains Yuri infantry.

actor-yarefn =
    .name = Slave Miner
    .description =
    Processes Ore and Gems into credits.
    Comes with five Slaves. Can undeploy into a vehicle.

actor-yaweap =
    .name = War Factory
    .description = Produces Yuri vehicles.

actor-yadome =
    .name = Psychic Sensor
    .description = Provides radar and unlocks advanced units.
    .psychic-reveal-name = Psychic Reveal
    .psychic-reveal-description = Reveals unexplored terrain around a chosen location.

actor-yawall =
    .name = Fortress Wall
    .description = Stops units and blocks enemy fire.

actor-yaggun =
    .name = Gatling Cannon
    .description =
    Anti-infantry base defense.
      Strong vs Infantry
      Weak vs Tanks, Aircraft

actor-init =
    .name = Initiate
    .description =
    Basic Yuri infantry with psychic attacks.
      Strong vs Infantry
      Weak vs Vehicles, Aircraft

actor-brute =
    .name = Brute
    .description =
    Heavy melee infantry.
      Strong vs Infantry, Light Vehicles
      Weak vs Tanks, Aircraft

actor-slav =
    .name = Slave

actor-pcv =
    .name = Construction Vehicle
    .description =
    Deploys into a Yuri Construction Yard.
      Special Ability: Deploys

actor-smin =
    .name = Slave Miner
    .description =
    Mobile refinery. Deploys into a Slave Miner.
      Special Ability: Deploys

actor-ltnk =
    .name = Lasher Light Tank
    .description =
    Fast light tank.
      Strong vs Vehicles
      Weak vs Infantry, Aircraft

actor-ytnk =
    .name = Gatling Tank
    .description =
    Anti-infantry and anti-air tank.
      Strong vs Infantry, Aircraft
      Weak vs Tanks

actor-yatech =
    .name = Battle Lab
    .description = Provides access to advanced Yuri technologies.

actor-yagrnd =
    .name = Grinder
    .description =
    Recycles units into credits.
    Also repairs vehicles.

actor-yadept =
    .name = Service Depot
    .description = Repairs vehicles and naval units.

actor-yayard =
    .name = Naval Yard
    .description = Produces Yuri naval units. Must be built on water.

actor-yapsyt =
    .name = Psychic Tower
    .description =
    Mind-controls nearby enemy units.
    Can control up to 3 units at once.
      Strong vs Infantry, Vehicles
      Weak vs Aircraft, Buildings

actor-natbnk =
    .name = Tank Bunker
    .description = Garrison a vehicle for protection.

actor-yagntc =
    .name = Genetic Mutator
    .description =
    Superweapon: Mutates infantry in the target area into Brutes.
    Maximum 1 can be built.
    .power-name = Genetic Mutator
    .power-description = Mutate infantry into Brutes owned by you.

actor-yappet =
    .name = Psychic Dominator
    .description =
    Superweapon: Mind-controls units and damages buildings.
    Maximum 1 can be built.
    .power-name = Psychic Dominator
    .power-description = Seize enemy units and shatter structures.

actor-virus =
    .name = Virus
    .description =
    Sniper infantry. Fires toxin darts.
      Strong vs Infantry
      Weak vs Vehicles, Aircraft

actor-caos =
    .name = Chaos Drone
    .description =
    Deploys to release chaos gas that drives nearby units berserk.
    Affected units attack allies first.
      Special Ability: Deploy

actor-tele =
    .name = Magnetron
    .description =
    Lifts and drags vehicles and ships. Damages buildings with a magnetic beam.
      Strong vs Vehicles, Buildings
      Weak vs Infantry, Aircraft

actor-mind =
    .name = Mastermind
    .description =
    Mind-controls multiple enemy units.
      Strong vs Infantry, Vehicles
      Weak vs Aircraft, Buildings

actor-disk =
    .name = Floating Disc
    .description =
    Hovering attack craft with laser weapons.
      Strong vs Ground, Aircraft
      Weak vs Anti-Air

actor-yhvr =
    .name = Hover Transport
    .description =
    Amphibious transport.
      Special Ability: Transport

actor-bsub =
    .name = Boomer
    .description =
    Submarine with torpedoes and ballistic missiles.
      Strong vs Ships, Ground
      Weak vs Anti-Sub

actor-bmisl =
    .name = Boomer Missile

dropdown-starting-cash =
    .label = Starting Cash
    .description = The amount of cash that players start with.

actor-camach =
    .name = Tech Machine Shop

actor-caslab =
    .name = Secret Tech Lab

actor-capowr =
    .name = Tech Power Plant


actor-camach-buildable =
    .description = Automatically repairs your mechanical units. Limit: one. Requires a Battle Lab.

actor-caslab-buildable =
    .description = Unlocks one random foreign specialty unit. Limit: one. Requires a Battle Lab.

actor-capowr-buildable =
    .description = Provides 200 power. Limit: one. Requires a Battle Lab.

actor-ggi =
    .name = Guardian GI
    .description = Heavy infantry that deploys an anti-armor and anti-air missile launcher.

faction-china-name = Dragon

actor-hollywood-arnd =
    .name = Arnold
    .description = Rapid machine gun fire against infantry.

actor-hollywood-stln =
    .name = Rambo
    .description = Machine gun against infantry; grenade launcher against buildings.

actor-hollywood-clnt =
    .name = Clint
    .description = Rapid pistol fire against infantry.

production-duration-label = Build / production time
production-duration-description = Global duration multiplier. Lower values finish sooner; vehicle base duration is reduced by 30%. The host selects this setting in multiplayer.
production-duration-50 = 50%
production-duration-60 = 60%
production-duration-70 = 70%
production-duration-80 = 80%
production-duration-90 = 90%
production-duration-100 = 100%

actor-schp =
    .name = Siege Chopper
    .description = Combat helicopter with an airborne machine gun.\nDeploy on land to use long-range artillery.\n  Strong vs Infantry, Buildings\n  Cannot attack Aircraft

actor-naindp =
    .name = Industrial Plant
    .description = Reduces vehicle and naval production costs by 25% while powered.\n  Maximum one per player

oil-income = Oil income
    .label = Oil income
    .description = Oil derrick cash per payout. Default: 200% (double).
ore-regrowth = Ore regeneration
    .label = Ore regeneration
    .description = Ore mine regeneration speed. Default: 130% (+30%).
gems-regrowth = Gem regeneration
    .label = Gem regeneration
    .description = Gem deposit regeneration speed. Default: 130% (+30%).

economy-rate-100 = 100%
economy-rate-130 = 130%
economy-rate-150 = 150%
economy-rate-200 = 200%
economy-rate-250 = 250%
economy-rate-300 = 300%
economy-rate-400 = 400%

republic-production-pla = Chinese Infantry
republic-production-caarmr = Training Center

actor-capars01-buildable =
    .description = Super Tesla defense with a 30-cell range.\nStrong vs ground targets. Requires power.\nConsumes 300 power. Build limit 1.

actor-howi-name = Howitzer

checkbox-ai-repair-buildings =
    .label = Repair buildings
    .description = Allow computer players to repair buildings.

checkbox-ai-capture-tech =
    .label = Capture tech structures
    .description = Allow computer players to capture tech structures.

checkbox-ai-superweapons =
    .label = Use superweapons
    .description = Allow computer players to use superweapons.

checkbox-ai-expand-base =
    .label = Expand bases
    .description = Allow computer players to expand bases.
