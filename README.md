# Ironmantle

A Windows front end for GemStone IV, built to work with Lich and to make playing several characters at once easier.

![Ironmantle during a hunt, with the Battlefield panel above the story window](docs/public/images/ironmantle.png)

**Just want to play?** Download the installer and read the guide at [IronmantlePublic](https://github.com/jbholtdev/IronmantlePublic). This repository is the source code.

## Build it

You need Windows, the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) and [Git LFS](https://git-lfs.com).

The artwork is about 1.6 GB. To get the code without it:

```powershell
$env:GIT_LFS_SKIP_SMUDGE = 1
git clone https://github.com/jbholtdev/Ironmantle
cd Ironmantle
dotnet run --project Ironmantle.csproj
```

For the artwork too, run `git lfs pull`.

## Test it

```powershell
dotnet test tests/Ironmantle.Tests
```

The tests need no game account, Lich or artwork, and never touch your own settings. GitHub runs them on every change.

## Find your way around

| Folder | What's in it |
| --- | --- |
| `Views`, `Controls` | Windows, pages and the panels |
| `ViewModels` | What the windows show and do |
| `Services` | Login, Lich, reading the game's feed, settings, updates |
| `Lich` | `libironmantle.lic`, for Lich scripts that work with Ironmantle ([guide](docs/public/lich-scripts.md)) |
| `Library` | Battlefield artwork, and the lists that say what each picture is for |
| `installer` | Builds the installer and the artwork downloads |
| `tests` | Unit tests |

## License

The code is under the [MIT license](LICENSE). The fonts in `Assets/Fonts` have their own license, included next to them. Creature descriptions in `Library` come from the game and its wiki, and aren't covered by the MIT license.
