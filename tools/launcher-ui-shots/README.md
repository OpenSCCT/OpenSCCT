# Launcher pictures and checks

Draws the launcher window in every state on made-up data, without opening it or using the network, and saves the
pictures under `local/launcher-ui`. It fails when text is cut off, controls overlap, the keyboard loses its place or a
page does not do what its buttons say.

```powershell
dotnet run --project tools/launcher-ui-shots                # every picture and every check
dotnet run --project tools/launcher-ui-shots -- maps        # only pictures with "maps" in their name
dotnet run --project tools/launcher-ui-shots -- --checks    # only the checks of behaviour
dotnet run --project tools/launcher-ui-shots -- --show      # open the window on made-up data
dotnet run --project tools/launcher-ui-shots -- --slide     # open it, move the blades and print how even the frames are
```

Each state is drawn at 1180x740, 720x480 and 1920x1080, some also at a larger display scale. The checks cover the
keyboard, names and progress for screen readers, questions, links to a map, switches, and rows that come and go.
