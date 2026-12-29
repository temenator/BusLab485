# BusLab 485 for Windows

[Download the English edition](https://github.com/temenator/BusLab485/releases/download/v0.4.3/BusLab485-0.4.3-Windows-EN.zip) · [User guide](docs/Manual_EN.md) · [Create a device profile](Passport_EN.txt) · [Русский](https://github.com/temenator/BusLab485)

BusLab 485 is a free Windows tool for commissioning Modbus RTU networks over RS-485. Watch a controller exchange frames, find a device with an unknown address, or test a PLC before the physical sensors and drives arrive.

![English BusLab interface with sample traffic, temperatures and drive states](docs/preview-en.png)

## Try it without an adapter

Extract the entire English ZIP to a writable folder. Run **BusLab.exe**, click **Open log** and select **Sensor03.bus**. Select ID **3**, choose **TH-485** below the grid and click **Assign**. You should see ten request/response pairs and temperatures of 24.5–24.6 °C.

## Pick a task

| Task | Control |
| --- | --- |
| Monitor a live network without sending requests | Listen → Record → Finish |
| Discover responding IDs on a test bus | Poll → Scan IDs |
| Inspect a register without a device profile | Poll → Add → Start |
| Simulate devices for a controller | Emulate or OWEN bench |
| Save names, addresses and profile assignments | Project |
| Add a device from a JSON file or local OWEN template | Import |

**Only one master may poll a bus at a time.** Use an isolated test bus for emulation. Disconnect physical actuators before testing controller outputs.

Requires Windows 10/11 and .NET Framework 4.8. The portable executable is unsigned. BusLab was field-tested on a parking garage ventilation system with OWEN equipment and variable-frequency drives. The English edition of 0.4.3 has passed software tests. No new hardware test was performed for the translation.

## Build and contribute

From the [source repository](https://github.com/temenator/BusLab485), run `python Source\build_en.py` on Windows with Python 3.9+ and .NET Framework 4.8. The script translates a temporary copy of the shared C# sources using Source/en.json, compiles it, runs offline tests and writes the English ZIP to bin. End users do not need Python.

[Report an issue](https://github.com/temenator/BusLab485/issues) with the app version, adapter model, serial settings and an anonymized frame pair. To contribute a device, submit a .bld.json example with the model, firmware, register reference and a short test description. Keep site data and third-party libraries private.
