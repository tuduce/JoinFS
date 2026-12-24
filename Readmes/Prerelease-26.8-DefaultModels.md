**Pre-release for testing** of the reworked default models: when no installed model fits another pilot's aircraft, JoinFS now picks a stand-in of the same kind of aircraft instead of the first model it found. Gliders with made-up type designators are recognised as gliders. Based on JoinFS v26.8 (`tuduce/JoinFS` main), branch `rework-default-models`. The program still reports itself as version 26.8.0.

## New Features

- **Default models per kind of aircraft.** The defaults are no longer kept per "typerole" (Single Prop, Airliner, Glider …) but per kind of aircraft, the way ICAO classifies it: single piston, twin piston, single and twin turboprop, regional turboprop, large propeller aircraft, single jet, light business jet, narrow-body and wide-body twin jet, three- and four-engine jets, the A380 class, piston, turbine and twin-engine helicopters, glider, motor glider, balloon, airship, microlight helicopter, gyrocopter and microlight aircraft.
  - JoinFS chooses each default itself from the models you have installed: a typical aircraft of that kind first, e.g. a Cessna 172 or Piper for a single piston, an A320 or 737 for a narrow-body twin jet.
  - Only real aircraft are chosen. Scenery objects and props that come as "aircraft" (bulldozers, fire trucks, jetway helpers …) and models whose type JoinFS could only guess from a word in the title are left out.
  - The models that come with MSFS 2024 have no type tag; JoinFS now recognises them by their title.
  - When nothing of a kind is installed, a related kind stands in: any helicopter for another helicopter, a gyrocopter or microlight helicopter gets a light helicopter, a glider gets a motor glider, then a light single. A balloon or airship is never shown as an aeroplane.
  - A single piston of at most 600 kg (Flight Design CT, Ikarus C42, VL-3 …) counts as a microlight aircraft.
- **Settings › Model Matching shows every kind of aircraft** with its default model, marked "automatic" when JoinFS chose it. A kind without a model of its own shows what it falls back to ("via Single-engine turbine helicopter"). Edit sets your own choice, Reset brings back the automatic one.
- **Gliders with made-up type designators are recognised.** ICAO gives individual designators only to powered gliders, so add-ons invent their own (`SZD-56-2`, `D2C`, `LS4`, `AS7`, `JS3-15`, `JS3-18`, `DG808S`, `AS33` …). These now count as glider (GLID) or motor glider (GLIM), and the glider is identified by its title (Diana 2, Discus-2c, K7 …). A plain glider is no longer taken for its powered version (a Discus-2c for a Discus 2cT).

## Changes

- **One matching engine.** The classic matching engine is removed, and the `--classicmatching` start parameter does nothing any more (it is accepted and logged, so old shortcuts keep working); the smart engine introduced in 26.6 is the only one.
- **Your old default entries are removed.** On first start, the old "Default SingleProp", "Default Airliner L2J M" … lines are taken out of your matching file. They were chosen blindly (which is why some installations showed a bulldozer or an A330 as default). Your own substitutions stay. If you had set a default yourself, set it again in Settings › Model Matching.

## For testers

- **Uninstall JoinFS 26.8 first.** These installers carry the same version number.
- **Hubs and console servers 26.8 work.** The network protocol is unchanged.
- To check a match, right-click another pilot's aircraft and choose Explain Match: when a default was used, the steps name the kind of aircraft, the classes that were tried and whether the default was chosen automatically or by you.
- Your own type data still goes into `aircraft-specs.user.json` in the JoinFS storage folder (same format as the built-in `aircraft-specs.json`), for example an alias for another made-up glider designator.

## Installation

Please follow the instructions for your simulator.

### MSFS2024 or MSFS2020

Please make sure that you have the .NET 8.0 runtime installed. You can download it from the [.NET download page](https://dotnet.microsoft.com/en-us/download/dotnet/8.0).

Download the installer corresponding to your simulator version (`JoinFS-FS2024-x64-26.8-DefaultModelsbeta.msi` or `JoinFS-FS2020-x64-26.8-DefaultModelsbeta.msi`).

### FSX or P3D

Please make sure that you have the .NET 8.0 runtime installed. You can download it from the [.NET download page](https://dotnet.microsoft.com/en-us/download/dotnet/8.0).

Download the installer corresponding to your simulator version (`JoinFS-FSX-x86-26.8-DefaultModelsbeta.msi` or `JoinFS-P3D-x86-26.8-DefaultModelsbeta.msi`).

Please make sure that you have the SimConnect SDK installed for your simulator version.

### XPLANE

Please make sure that you have the .NET 8.0 runtime installed. You can download it from the [.NET download page](https://dotnet.microsoft.com/en-us/download/dotnet/8.0).

Download `JoinFS-XPLANE-x64-26.8-DefaultModelsbeta.msi`. Start JoinFS with X-Plane closed and install the plugin using the "Install X-Plane Plugin" button in the settings.

### CONSOLE

`JoinFS-CONSOLE-x64-26.8-DefaultModelsbeta.zip`, compiled for `x64`.
