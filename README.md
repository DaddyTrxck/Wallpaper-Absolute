![Wallpaper Absolute](github-banner.png)

WALLPAPER ABSOLUTE — BETA 1 BUILDER
==================================

Thanks for helping build Wallpaper Absolute. This folder contains the Python builder,
the build instructions, and the complete application source.

QUICK START
-----------
1. Extract the builder folder to a normal writable location.
2. Open the extracted folder in Windows Terminal or Command Prompt.
   Windows 11: right-click the folder and choose “Open in Terminal”.
3. Run:

       python build.py

4. Wait for the restore and Windows compilation to finish.
5. When the build succeeds, Wallpaper Absolute.exe appears directly beside build.py.

After a successful build, the folder contains exactly:

       build.py
       README.txt
       Source\
       Wallpaper Absolute.exe

The builder does not create a customer ZIP, Legal folder, logs folder, Output folder,
or any other persistent packaging directory. Temporary build files under Source\bin
and Source\obj are automatically removed after the build attempt, whether it succeeds
or fails. The supplied Source folder therefore stays source-only.

BUILD REQUIREMENTS
------------------
- Windows 10 or Windows 11. The WPF application must be compiled on Windows.
- Python 3.8 or newer. Only Python's standard library is used; no pip installs are needed.
- .NET SDK 8.0 or newer, with Windows desktop/WPF build targets available.
- Internet access for the first NuGet restore, unless required packages are already cached.
- NuGet access to restore Microsoft.NETFramework.ReferenceAssemblies 1.0.3 and its
  .NET Framework 4.8 reference pack.
- Enough free disk space for the source, temporary build output and final executable.
- The application targets Windows 10/11 and .NET Framework 4.8. The target PC needs
  .NET Framework 4.8 or a compatible later 4.x runtime.

VALIDATION
----------
To validate the supplied source and all 130 official wallpaper hashes without compiling:

       python build.py --self-test

BUILD
-----
To restore build-time references, compile the application, verify the resulting Windows
executable and place it beside this README:

       python build.py

OUTPUT
------
The only generated deliverable is:

       Wallpaper Absolute.exe

It is placed in this same folder, beside build.py and README.txt. The builder verifies
the executable's Windows PE signature, minimum file size and SHA-256 after copying it.
The success message is displayed only after those checks pass.

The builder does not create a Wallpaper-Absolute-Beta-1.zip or any other ZIP file.
It does not generate persistent build logs. If a build fails, the error and relevant
compiler output are displayed in the terminal; run the command again after correcting
the reported issue.

SOURCE CONTENTS
---------------
Source\ contains only the Wallpaper Absolute application project and its required
source files, official wallpaper assets, logo, icon and splash resources. Build output
is removed from Source\ after every build attempt.

PRIVACY
-------
The builder uses NuGet only to restore build-time dependencies. The application is
designed to keep personal wallpaper libraries, preferences, cache, backups and settings
on the user's own computer. The application does not require a Wallpaper Absolute account.

BETA SUPPORT
------------
For beta questions, message x1.0x on Discord. When reporting a build problem, copy the
error text from the terminal. Do not share passwords, private keys or unrelated personal data.
