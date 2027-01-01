# Mission Planner for Linux, on .NET 10

Mission Planner without Mono: its pages are the library `MissionPlannerLib`, which the phones use too, and this program gives them a window, the mouse, the keys and the graphics chip. All dialogs and second windows are inside that one window.

## Build and run

With the .NET 10 SDK, and the submodules of this repository:

```sh
dotnet build MissionPlannerLinux -c Release -p:LibDesktop=true
bin/Release/linux/MissionPlanner
```

`LibDesktop=true` has to be on the command line, since every project of the build needs it. To run, it needs these packages of Ubuntu 24.04, or their like: `dotnet-runtime-10.0`, `libsdl2-2.0-0`, `libdecor-0-plugin-1-gtk` for the window's frame on Wayland, `fonts-liberation`, and `gstreamer1.0-plugins-good` and `gstreamer1.0-plugins-bad` for video.

With `MP_FRAMES=1` in its environment it prints each second how many frames and camera pictures it has shown.

## Tests

`MissionPlannerLinux.Tests` uses the program as a person does, with `xdotool`, `xclip`, `setxkbmap` and ImageMagick on a screen in memory. A process can hold one Mission Planner, so each class of tests runs by itself:

```sh
dotnet build MissionPlannerLinux.Tests -c Release -p:LibDesktop=true
xvfb-run -s "-screen 0 1920x1080x24" dotnet test MissionPlannerLinux.Tests -c Release --no-build \
  -p:LibDesktop=true --filter ClassName=MissionPlannerLinux.Tests.WindowTests
```

`SimulatorTests` flies ArduPlane's simulator. It looks for ArduPilot's own x86-64 build of it and for `plane.parm` in `/opt/arduplane`, and starts it with `qemu-x86_64`. The tests save their pictures in the folder that `PICTURES` names.
