# Playlist Privacy (Jellyfin server plugin)

Keeps every playlist owned by the listed users private, in every client.

Jellyfin only lets a playlist's owner change its visibility, and admins can't
override that. This plugin switches a listed user's playlist back to private:

- as soon as it is created or saved as public (`ItemAdded`/`ItemUpdated`), and
- at every server start and once a day, through the scheduled task
  "Enforce private playlists" (Dashboard → Scheduled Tasks → Library).

It only turns off public access (`OpenAccess`). Shares with named users are
left alone, which matches what Jellyfin calls "private".

## Configuration

The user IDs live only on the server, in
`/var/lib/jellyfin/plugins/configurations/Jellyfin.Plugin.PlaylistPrivacy.xml`:

```xml
<?xml version="1.0" encoding="utf-8"?>
<PluginConfiguration xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" xmlns:xsd="http://www.w3.org/2001/XMLSchema">
  <PrivateOwnerIds>
    <string>USER-ID-HERE</string>
  </PrivateOwnerIds>
</PluginConfiguration>
```

Restart Jellyfin after editing the file. Or change the config without a restart
through the API with an admin key:
`GET`/`POST /Plugins/a180492d951c424bb8f5546965c21dbf/Configuration`.
User IDs are listed in `GET /Users`.

## Build

It needs the .NET 9 SDK and builds against the `Jellyfin.Controller`
NuGet package, matched to the server's version (10.11.x):

```bash
dotnet build -c Release
```

## Install

```bash
D="/var/lib/jellyfin/plugins/Playlist Privacy_1.0.0.0"
sudo install -d -o jellyfin -g jellyfin "$D"
sudo install -m 0644 -o jellyfin -g jellyfin \
  bin/Release/net9.0/Jellyfin.Plugin.PlaylistPrivacy.dll meta.json "$D/"
sudo systemctl restart jellyfin
```

When Jellyfin moves to a new minor version (10.12), raise the package version
and `targetAbi` in `meta.json`, then rebuild.

## Remove

Delete the plugin folder and the configuration XML, then restart Jellyfin.
Playlists it made private stay private until their owners change them.
