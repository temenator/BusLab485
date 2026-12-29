# BusLab 485 · User guide

[English home](../README_EN.md) · [Device profile guide](../Passport_EN.txt) · [Русское руководство](https://github.com/temenator/BusLab485/blob/main/docs/Manual_RU.md)

## 1. Set up the connection

Download the English ZIP and extract the entire folder to a writable location. Keep the two language editions in separate folders. Run **BusLab.exe**. The port starts closed.

In Windows Device Manager, watch which COM port appears when you connect your adapter. Close other applications using that port. Select the COM number, baud rate, data bits, parity and stop bits in BusLab. The sample uses **9600 8N1**. Some sensors start at 4800 baud.

Confirm the wiring and isolation requirements for your equipment. Leave the termination of an operating network unchanged. If a PLC is already polling the line, start with **Listen**. Stop the other master before scanning or polling. Use an isolated bus for emulation and disconnect real actuators.

## 2. Monitor traffic and record a session

1. Click **Listen**. This window does not transmit. With no active master the line may remain silent.
2. Wait for a few cycles. A request identifies the intended recipient. A matching reply shows the device responded.
3. Select a row, choose a profile below the grid and click **Assign**. Checked IDs take priority over the selected row. Double-click a device to inspect its latest values.
4. Click **Record**, choose a .bus file and click **Finish** when done. **Pause display** freezes the view while capture continues. Start a new file before a long recording grows beyond the viewer limit of 32 MB.
5. Save the project separately. For replay, load the .blp project first, then choose **Open log**. This resets statistics while retaining assignments. Use **Reset** for a clean session.

![Sample session in the English interface](preview-en.png)

**Offline exercise.** Open Sensor03.bus and assign TH-485 to ID 3. The request `03 03 00 01 00 01 D4 28` asks for one holding register at address 1. The response `03 03 02 00 F6 41 C2` contains 00 F6. This is 246 in decimal. Multiplying by 0.1 gives **24.6 °C**.

Traffic labels include REQ (read request), WRT (write request), RSP (response), ECHO (matching write acknowledgement), EX (Modbus exception) and RAW (unparsed bytes). PC timestamps show when Windows delivered the bytes. USB buffering can combine or split frames, so identical timestamps do not imply an instant reply.

## 3. Find an ID and read registers

Stop listening. Open **Poll → Scan IDs** with or without a project. For the example bench, enter IDs 1–29, FC03 and FC04, register 1 and a timeout of 250 ms. Click **Scan**, check the desired results and select **Add to project**. Reopen **Poll**.

Exception 02 confirms that an ID responded but rejected the register address. Try a known register from the manual. A silent device may simply ignore unsupported requests. If scanning multiple baud rates or formats, retain one consistent set of serial parameters for each project.

**Without a profile**, enter ID 3, FC03, start register 1 and one word. Click **+ Add → Start**. Compare HEX with unsigned U16 and signed I16. Enter the decimal address from the frame. If 40001 denotes the first holding register, the on-wire address for 40002 is 1.

**With a profile**, check only the required points and click **Start**. Poll reads FC03 and FC04 one word at a time. It skips FC06 writes. Verify the example humidity scale against the manual for your own sensor.

## 4. Save a project and move it to another PC

Use **Project → Add ID manually** or **Project → Open project** and select Ventilation_R36.blp. Check the devices that share a profile and click **Assign**. Enter a descriptive name and click **Rename**. Use **Project → Save IDs, names and profiles**.

Transfer the .blp file and the Profiles folder together. Select the correct COM port on the second PC. Keep the .bus capture separately. **CSV snapshot** exports a report of the latest values. User-defined names and imported profile descriptions retain their original language.

## 5. Test with two adapters

Connect two adapters on an isolated test bus. Start two copies of BusLab. COM8 and COM6 below are examples.

| Window | Action |
| --- | --- |
| First, COM8 | Open Ventilation_R36.blp, select 9600 8N1, open **Emulate** and click **Start**. |
| Second, COM6 | Select 9600 8N1. Scan IDs 1–29, then poll ID 3, FC03, register 1. |
| First | Change the temperature RAW value to 246, then 250. |
| Second | Check for 246 → 250, or 24.6 → 25.0 °C with scaling enabled. |

To use a PLC as master, stop polling from the second window first. Avoid physical devices that share an emulated ID.

**Emulate** uses checked IDs that have profiles. With no checkmarks, it uses all assigned profiles. Values start at the last readings, or zero if unknown. It supports FC03, FC04 and FC06 on simulated registers. It does not simulate motor dynamics.

**OWEN bench** has its own COM selection and uses Map.csv. The example has 28 IDs and 106 variables. IDs 2–4 and 13–15 represent sensors. The remaining IDs through 29 represent drives. Default delays are 50 ms for sensors and 10 ms for drives. Edit a white delay cell and press Enter. The range is 0–5000 ms per ID. Actual round-trip time also includes serial transmission and Windows scheduling.

To test a timeout, record the normal response first. Increase the delay for one ID beyond the controller timeout. Watch for missed replies and restore the original setting. New bus traffic can cause a pending reply to be cancelled. Use **Reset faults** to restore the bench defaults.

## 6. Import a device

Choose **Import → Open .dvtpe or .bld.json templates**. Select Examples/TH-485_Field.bld.json, review the points and click **Import**. Assign TH-485 Field to ID 3 and replay Sensor03.bus. After editing files manually, choose **Profiles → Reload CSV and JSON**.

The [profile guide](../Passport_EN.txt) explains how to use a vendor register map. You can also import local OWEN Logic templates or load a network from an .owle project. Check skipped operations and verify scaling before use.

**TH-485** opens a separate sensor configuration tool. When changing baud rate, connect only one sensor and stop any other master. The configuration command does not include a target ID.

## 7. Troubleshooting

| Symptom | Check |
| --- | --- |
| Access denied | Close terminals, configuration utilities or other windows using the same COM port. |
| Receive works but transmit fails | Check direction control. On the tested BOLID S2000-USB with XR21B1411, RS-485 and Active High were required. Other adapters may differ. |
| RAW frames or CRC errors | Check baud rate, parity, polarity and whether another master is transmitting. |
| Replies but incorrect readings | Check function, address offset, signedness, scale and units. |
| Emulator stays silent | Check port selection, assigned IDs, profile, register support and master timeout. |

For [bug reports](https://github.com/temenator/BusLab485/issues), include line settings and a short anonymized example of a request and response.
