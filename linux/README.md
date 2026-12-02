# Project 1.27 on Linux

The Linux launcher runs directly under Mono WinForms. GTA V Legacy runs through Steam Proton, Wine, or Proton via [umu-launcher](https://github.com/Open-Wine-Components/umu-launcher).

## Build and run

Each branch push creates a GitHub release with an x86-64 AppImage named `Project127.latest.BRANCH.AppImage`. Characters such as slashes in branch names become hyphens in the filename. The AppImage bundles Mono WinForms. Give the downloaded file execute permission and run it, or add `--appimage-extract-and-run` on a system without FUSE.

Download the matching `.AppImage.sha512` file alongside the AppImage and run `sha512sum --check Project127.latest.BRANCH.AppImage.sha512` from that directory. The desktop entry's `X-AppImage-Version` records the short commit hash.

Install Mono with `mcs` and its WinForms libraries, `libgdiplus`, and GNU Make from your distribution. The desktop requires X11 or XWayland.

From the repository root, run:

    make -C linux
    ./linux/bin/project127

The files `linux/bin/project127` and `linux/bin/Project127.Linux.exe` can be moved together. The application embeds the repository's component manifest at build time.

To add Project 1.27 to your application menu, install it to a prefix on your desktop session's path. For a user-local installation with the standard XDG directories, run:

    make -C linux install PREFIX="$HOME/.local"

The default system prefix is `/usr/local`. Package builds can stage the files using `DESTDIR`.

## Set up GTA V Legacy

1. Install and start the current version of GTA V **Legacy** through your retailer. Sign in to Rockstar and reach the game's main menu at least once. Close GTA V and the Rockstar Games Launcher.
2. Open Project 1.27. For Steam, use **Detect Steam** to select the game and Proton prefix. For a separate Wine or umu setup, browse to the GTA V Legacy game folder and the initialized prefix that ran it. Select the prefix directory containing `drive_c` and `system.reg`. For Steam Proton that directory ends in `compatdata/271590/pfx`.
3. Select **Steam** or **Rockstar**, the game runner, and version **1.24**, **1.27**, or **1.29**. Use the Steam runner with an installation detected from Steam. The Wine and umu runners use the selected prefix.
4. Select **Downgrade** to fetch and verify the required components. Select **Launch GTA V** to start the downgraded build in Social Club offline mode. A background process restores the original Social Club installation after the game exits, even if you close Project 1.27.
5. Select **Restore original files** before updating, verifying, or running the current game through the retailer. This also recovers the game and Social Club files after an interrupted switch.

Steam can spend several minutes processing shaders before GTA V starts. Project 1.27 keeps the downgraded Social Club files in place while Steam reports a pending launch.

If the game folder is unavailable, select the original Wine or Proton prefix and use **Restore Social Club** to recover just that prefix. Close GTA V and the Rockstar Games Launcher first.

Project 1.27 checks for GTA processes using the selected game folder or Wine prefix before changing files. A separate installation can keep running when Linux exposes enough process information to identify both its game folder and prefix.

**Verify downgrade** checks the installed files against the recovery journal. A new downgrade also saves the verified Social Club archive beside the journal, so clearing the download cache or updating Project 1.27 does not change the components used by the installed downgrade.

Project 1.27 stores per-user settings and download data under `$XDG_CONFIG_HOME/project-127` and `$XDG_CACHE_HOME/project-127`, with fallbacks under the user's .config and .cache directories. It flushes the staged files and recovery journal before modifying the active installation. Filesystems that support directory flushing also commit each rename before the next step. Original files remain in hidden recovery directories beside the files they replace. Keep those directories while downgraded. If a retailer or mod changes a switched game file, restore keeps the changed copy in the reported recovery directory.

Before launching a downgraded game, Project 1.27 checks the age of the newest Rockstar offline sign-in file it finds in the selected prefix. The desktop launcher asks whether to proceed if the file is missing or more than five days old. The command line prints the same warning and continues. If offline authentication has expired, restore the current version and start it through the retailer to renew the login before downgrading again.

Each attempt handed to a game runner has a private launch log in `$XDG_STATE_HOME/project-127/launches` or `~/.local/state/project-127/launches`. The launcher shows the exact path. The log includes runner output, early exit errors, and the background Social Club recovery outcome for downgraded launches. An existing Steam client may write additional game output to its own logs.

Use **Save files** to import or export save slots from the selected prefix. The launcher looks for Rockstar profiles in the prefix and also accepts a profile folder you choose. **Practice saves** downloads and verifies the existing Project 1.27 save pack and lets you copy a named save into an in-game slot. Replacing a slot keeps a timestamped backup beside it.

Use **Notes** to open an existing Project 1.27 note file or the bundled Epsilon% example in a separate window. Move it to a second monitor or select **Always on top**. Use **Ctrl+Left** and **Ctrl+Right** to change chapters and **Ctrl+R** to reload the file. The Linux window supports chapter labels and the local clock. Live game variables and automatic game-driven chapter changes require the Windows overlay.

The Linux launcher uses the existing Social Club launch components for Steam and Rockstar. Epic, DragonEmu authentication, the Windows overlay, and Windows-specific patching and input tools are currently outside the Linux launcher.

## Command line and tests

After saving settings in the desktop app, run `./linux/bin/project127 status`, `downgrade`, `verify`, `launch`, `restore`, or `restore-social-club`. The command-line and desktop actions use the same component and recovery code.

    make -C linux test

With Xvfb, xauth, xdotool, xclip, and desktop-file-utils installed, `make -C linux test-desktop` also stages the application menu install and checks the WinForms windows. The Linux GitHub Actions workflow runs both targets on Ubuntu 24.04.
