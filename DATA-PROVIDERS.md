# Adding a car data provider (optional)

Out of the box the plugin uses **iRacing's own shift lights** and nothing else. You can add per-car
data from an open source of your choice to get:

- each car's **real dash pattern**: which LEDs light in which order, their colours, the flash rate;
- **per-gear shift points**;
- shift points for **games other than iRacing**.

In iRacing, the live shift-light RPMs always win; a provider's file then only adds the colour pattern.

## Where the plugin looks

```
C:\ProgramData\SimucubeWheelLeds\cardata\
    manifest.json
    iracing\<car>.json
    assettocorsacompetizione\<car>.json
    ...
```

The folder is shared by every Windows account. The plugin reads `manifest.json` once (restart SimHub
after changing it) and a car's file whenever you change car.

### `manifest.json`

Maps SimHub's car id (the property `DataCorePlugin.GameData.CarId`) to a car file:

```json
{
  "cars": [
    { "carName": "Mazda MX-5 Cup", "carId": "mx5 mx52016", "path": "iracing/mx5-mx52016.json" }
  ]
}
```

`carId` must be exactly what SimHub reports, and `path` must be `<game folder>/<file>`. Game folders:

| SimHub game | Folder |
|---|---|
| iRacing | `iracing` |
| Assetto Corsa Competizione | `assettocorsacompetizione` |
| Assetto Corsa | `assettocorsa` |
| Assetto Corsa EVO | `assettocorsaevo` |
| Automobilista 2 | `automobilista2` |
| Le Mans Ultimate | `lmu` |

Adding a game means one line in `GameFolders` in `src/CarData.cs`.

### A car file

```json
{
  "ledColor": ["#FF00FF00", "#FF00FF00", "#FFFFFF00", "#FFFFFF00", "#FFFF0000", "#FFFF0000"],
  "redlineBlinkInterval": 150,
  "ledRpm": [
    {
      "1": [7400, 6600, 6800, 7000, 7100, 7200, 7300],
      "2": [7400, 6700, 6900, 7050, 7150, 7250, 7350],
      "6": [7500, 6900, 7000, 7100, 7200, 7300, 7400]
    }
  ]
}
```

- `ledRpm`: per gear, `[shift RPM, RPM at which car LED 1 lights, LED 2, ...]`, car LEDs left to
  right as on the real dash; `0` = that LED isn't used in this gear.
- `ledColor`: one `#AARRGGBB` colour per car LED, same order.
- `redlineBlinkInterval`: flash period at the shift point, in milliseconds.

The car's LED count doesn't need to match the wheel: the pattern is stretched over the wheel's rev
lights.

## Using an existing open dataset

This format is the one used by **Lovely Car Data**
([github.com/Lovely-Sim-Racing/lovely-car-data](https://github.com/Lovely-Sim-Racing/lovely-car-data)),
a community dataset of shift lights for many cars in several games. Its `data` folder has a
`manifest.json` and per-game car files in exactly this layout. To use it, download that `data`
folder's contents into `C:\ProgramData\SimucubeWheelLeds\cardata` and restart SimHub.

Check the dataset's terms before using or sharing it; this repository doesn't include or download any
third-party data.

## Your own data

You can also write car files yourself, for example by reading the shift-light points from a car's
manual or watching its dash in game. Start with one car, check `SavuLedsPlugin.Status` and the wheel,
then add more.
