## New Features

- **Default models per kind of aircraft.** The defaults are no longer kept per "typerole" (Single Prop, Airliner, Glider …) but per kind of aircraft, the way ICAO classifies it: single piston, twin piston, single and twin turboprop, regional turboprop, large propeller aircraft, single jet, light business jet, narrow-body and wide-body twin jet, three- and four-engine jets, the A380 class, piston, turbine and twin-engine helicopters, glider, motor glider, balloon, airship, microlight helicopter, gyrocopter and microlight aircraft. (Thanks @joeherwig for the contribution)

  - JoinFS chooses each default itself from the models you have installed: a typical aircraft of that kind first, e.g. a Cessna 172 or Piper for a single piston, an A320 or 737 for a narrow-body twin jet.
  - Only real aircraft are chosen. Scenery objects and props that come as "aircraft" (bulldozers, fire trucks, jetway helpers …) and models whose type JoinFS could only guess from a word in the title are left out.
  - The models that come with MSFS 2024 have no type tag; JoinFS now recognises them by their title.
  - When nothing of a kind is installed, a related kind stands in: any helicopter for another helicopter, a gyrocopter or microlight helicopter gets a light helicopter, a glider gets a motor glider, then a light single. A balloon or airship is never shown as an aeroplane.
  - A single piston of at most 600 kg (Flight Design CT, Ikarus C42, VL-3 …) counts as a microlight aircraft.

- **Settings › Model Matching shows every kind of aircraft** with its default model, marked "automatic" when JoinFS chose it. A kind without a model of its own shows what it falls back to ("via Single-engine turbine helicopter"). Edit sets your own choice, Reset brings back the automatic one. When your choice cannot stand in for an aircraft (a P-51 for a glider), JoinFS uses its own. (Thanks @joeherwig for the contribution)

- **Gliders with made-up type designators are recognised.** ICAO gives individual designators only to powered gliders, so add-ons invent their own (`SZD-56-2`, `D2C`, `LS4`, `AS7`, `JS3-15`, `JS3-18`, `DG808S`, `AS33` …). These now count as glider (GLID) or motor glider (GLIM), and the glider is identified by its title (Diana 2, Discus-2c, K7 …). A plain glider is no longer taken for its powered version (a Discus-2c for a Discus 2cT). (Thanks @joeherwig for the contribution)

- **Dark mode.** Under Settings › User Interface › Theme you can now choose between Light and Dark. The change applies at once, without a restart, and JoinFS remembers it. In dark mode the Home map is dimmed as well, while the aircraft and their labels stay bright. Light remains the default.

## Changes

- **One matching engine.** The classic matching engine is removed, and the `--classicmatching` start parameter does nothing any more (it is accepted and logged, so old shortcuts keep working); the smart engine introduced in 26.6 is the only one. (Thanks @joeherwig for the contribution)

- **Your old default entries are removed.** On first start, the old "Default SingleProp", "Default Airliner L2J M" … lines are taken out of your matching file. The automated defaults were chosen blindly (which is why some installations showed a bulldozer or an A330 as default). Your own substitutions stay. If you had set a default yourself, set it again in Settings › Model Matching.

## Installation

Please follow the instructions for your simulator.

### MSFS2024 or MSFS2020

Download the installer corresponding to your simulator version (`JoinFS-FS2024-Setup-26.10.exe` or `JoinFS-FS2020-Setup-26.10.exe`) and run it.

### FSX or P3D

Download the installer corresponding to your simulator version (`JoinFS-FSX-Setup-26.10.exe` or `JoinFS-P3D-Setup-26.10.exe`) and run it.

Please make sure that you have the SimConnect SDK installed for your simulator version.

### XPLANE

Download the installer (`JoinFS-XPLANE-Setup-26.10.exe`) and run it.

If you are installing JoinFS for the first time, start JoinFS before starting XPLANE. From JoinFS install the plugin into XPLANE using the "Install XPLANE Plugin" button in the settings dialog.

### CONSOLE

The `CONSOLE` variant is available for `x64` and `ARM64` architectures. It does not update itself.

Please make sure that you have the .NET 10.0 runtime installed: there is no installer to add it for you. You can download it from the [.NET download page](https://dotnet.microsoft.com/en-us/download/dotnet/10.0).

Download the ZIP file for your architecture (`JoinFS-CONSOLE-x64-26.10.zip` or `JoinFS-CONSOLE-ARM64-26.10.zip`) and extract it to a folder of your choice. Follow the instructions in the `Old-Readme.txt` file.
