# Releasing the Windows app

Needs the .NET 10 SDK (the app targets .NET 8, but Avalonia's analyzers need SDK 10; see `desktop/global.json`) and `makensis` (`brew install makensis`).

1. Set the version in `desktop/Directory.Build.props` and `VERSION` in `desktop/installer/ostra.nsi`. Update `CHANGELOG.md`.
2. In `desktop/`:

```bash
dotnet test Ostra.sln -c Release
```

```bash
dotnet publish src/Ostra.Desktop -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish/win-x64
```

```bash
LC_ALL=en_US.UTF-8 makensis installer/ostra.nsi
```

Without `LC_ALL`, `makensis` on a Mac stops with `std::bad_alloc`.

3. Record the installer's checksum and give it out with the file:

```bash
shasum -a 256 installer/Ostra-Setup-*.exe
```

4. Try the installer on a Windows PC: install, start, back up, uninstall, and check the books are still there.
5. Tag the commit that was built, then push the tag:

```bash
git tag -a v1.0.0 -m "Ostra 1.0.0"
```

```bash
git push origin v1.0.0
```

The installer and the app are not signed.
