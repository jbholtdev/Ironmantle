# Building Ironmantle

**Just want to play?** See the [front page](README.md).

## Build it

You need Windows, the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) and [Git LFS](https://git-lfs.com).

The artwork is about 1.7 GB. To get the code without it:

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

## Change the guides

The guides are in `docs`, with `csharp-scripts.md` and `lich-scripts.md` next to this file. They are built into the program too, for **Menu > Help**. A new guide shows up there once it's in the list in `docs/README.md`. The tests check every link, picture and C# example.

The pictures come from the real panels, with made-up characters. To take them again, with the artwork in place:

```powershell
$env:IRONMANTLE_PICTURES = "$PWD\docs\images"
dotnet test tests/Ironmantle.Tests --filter "FullyQualifiedName~Tests.Pictures"
Remove-Item Env:IRONMANTLE_PICTURES
```

## Find your way around

| Folder | What's in it |
| --- | --- |
| `Views`, `Controls` | Windows, pages and the panels |
| `ViewModels` | What the windows show and do |
| `Services` | Login, Lich, reading the game's feed, settings, updates |
| `Lich` | `libironmantle.lic`, for Lich scripts that work with Ironmantle ([guide](lich-scripts.md)) |
| `Library` | Battlefield artwork, and the lists that say what each picture is for |
| `Scripting` | Runs C# scripts in a process of their own, and what they can use ([guide](csharp-scripts.md)) |
| `installer` | Builds the installer and the artwork downloads |
| `tests` | Unit tests |

## Make a release

1. Raise `<Version>` in `Ironmantle.csproj` and write what changed in `installer/notes.md`.
2. Merge to `main`, then push a tag with the same version, such as `v1.1.8`.
3. GitHub runs the tests, builds the installer and packs any new artwork, then makes a draft release.
4. Read the draft on the Releases page and publish it.

Never delete an old release that has `art-*.zip` files. New versions still download their artwork from it.
