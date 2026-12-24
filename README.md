# Ship Blueprints

Save a boat's sails, parts and paint at the shipyard and load them back later.

## Features

- A Blueprints button beside Exit shipyard opens a panel with the blueprints saved for the hull on the cradle.
- Save stores every sail (type, mast, height, size and color), every part option and the hull paint under a
  name. Unpaid changes in the order are saved too, so a design can be saved without buying it.
- Load puts the blueprint on the boat as a normal shipyard order. The order list shows the price, Confirm
  buys it and Cancel puts the boat back.
- Sails already installed that match the blueprint are kept at no cost. Installed sails that are not in the
  blueprint are removed with the usual half refund.
- Each blueprint gets a picture of the boat, taken from the shipyard camera when it is saved.
- Selecting a blueprint shows what loading it would do: sails kept, ordered and removed, part options
  changed, parts repainted, and anything this shipyard cannot do, such as a sail it does not sell.
- Export copies a blueprint to the clipboard as a code you can paste to another player. Import adds the
  blueprint from a code on the clipboard.
- Blueprints are shared by every save.

## Using it

1. Take a boat into a shipyard and press Blueprints.
2. Type a name and press Save (or Return).
3. To load, select a blueprint in the list and press Load.
4. The panel closes when the blueprint is on the boat. It stays open if something could not be loaded, such
   as a sail this shipyard does not sell.
5. Check the order list, then press Confirm to buy the changes or Cancel to undo them.

Loading replaces the current unpaid order, so save first if you want to keep changes you have not bought.

## Blueprint files

Blueprints are saved in the BepInEx config folder, one folder per hull:

```
BepInEx\
  config\
    ShipBlueprints\
      Brig\
        Trade rig.json
        Trade rig.png
```

Export and Import share a blueprint without its picture. To include the picture, send the .json and the
.png. The other player puts them anywhere under `BepInEx\config\ShipBlueprints`. The hull is stored inside
the file, so the folder name does not matter.

## Installation

Requires BepInEx 5 (x64).

Download the .zip from the latest [release](https://github.com/DiamondMiner99/sailwind-blueprints/releases)
and extract it into your Sailwind folder. The folder structure should look like:

```
BepInEx\
  plugins\
    ShipBlueprints\
      ShipBlueprints.dll
```

Built against Sailwind 1.0.5.

## Compatibility

- Sails and part options added by other mods are saved and loaded like stock ones. They are stored by name,
  so a blueprint still loads after the mod list changes. Anything that no longer exists is listed and
  skipped.
- [Shipyard Expansion](https://github.com/NANDbrew/ShipyardExpansion): spar angle, jib flip and sail
  texture are saved and loaded as well. Without Shipyard Expansion those settings are left at their
  defaults.
- A shipyard only orders sails it sells and sail and paint colors it offers, the same as its own buttons.
  Sails already on the boat are kept either way. With All Sail Colors installed, every color is allowed.
- Modded boats work if they use the stock shipyard customization.

## Config

Options are in `BepInEx/config/com.diamondminer99.shipblueprints.cfg` or the F1 menu if you have the
[BepInEx Configuration Manager](https://github.com/BepInEx/BepInEx.ConfigurationManager).

- `SaveThumbnails`: take a picture of the boat when saving and show pictures in the list.
- `YardSailsOnly`: only order sails the shipyard sells. Turn off if another mod lets a shipyard sell sails
  without adding them to its sail list.
- `YardColorsOnly`: only use sail and paint colors the shipyard offers. A sail in another color gets the
  shipyard's first color, and paint in another color is left as it is.
- `FromExitX`, `FromExitY`: where the Blueprints button sits, measured from the Exit shipyard button.

## Limits

- A blueprint only loads onto the hull it was saved from.
- Settings that mods other than Shipyard Expansion add to sails are not saved.

## Building

```
dotnet build src/ShipBlueprints/ShipBlueprints.csproj -c Release -p:GameDir="C:\Program Files (x86)\Steam\steamapps\common\Sailwind"
```

`GameDir` defaults to the Steam path above.

## License

MIT
