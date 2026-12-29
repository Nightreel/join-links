# Join Links for Jellyfin

> **Early test version.** Tested on throwaway Jellyfin 10.11.5 and 12.4 servers, not yet on many real ones. Please report what goes wrong under Issues. For a security problem, use "Report a vulnerability" on the Security tab instead.

A Jellyfin plugin by Nightreel. You pick a person and get a link. They open it, tap once, and the app has your server and is signed in. Nobody types an address or a password.

- A link signs in one device, once. It ends after 1 hour, 24 hours or 7 days, and you can cancel it before it is used.
- Never for administrators or accounts that are switched off. (If you make somebody an administrator later, the devices they are signed in on become an administrator's too, however they signed in.)
- The plugin talks to nobody. It sends nothing to Nightreel or anyone else.
- A link opens a web page, by default Nightreel's (go.nightreel.ca). That website sees that somebody opened it, as every website does. The secret part stands after `#`: a browser does not send it, but the page itself reads it to sign the person in. You can set another page.
- The app that opens the link has to know join links. Nightreel does; any other app may: see [PROTOCOL.md](PROTOCOL.md).

This is not a Jellyfin project product. Jellyfin is a project of its own: https://jellyfin.org

## Install

1. In Jellyfin, open Dashboard, Plugins, and add a repository (called "Manage Repositories" or "Repositories", depending on your version) with this address:

       https://raw.githubusercontent.com/nightreel/join-links/main/manifest.json

2. Find Join Links in the plugin list, install it, and restart Jellyfin.

## Before you start

- Jellyfin 10.11 or 12, with Quick Connect switched on (Dashboard, General).
- An address that people can reach. For someone outside your home it starts with `https://`.
- An account for each person (Dashboard, Users). If it is one of Jellyfin's own accounts and has no password, making a link gives it a long random one, because without one anybody who knows the name can sign in. Accounts from a directory (LDAP) are left as they are.

## How to use it

1. Dashboard, Join Links: fill in your server's address under Settings and save.
2. Pick the person, press Make a link, and send it to them only. Whoever opens it first gets in.
3. The list shows if it was used, when, and what the device calls itself. To sign a device out again, remove it under Dashboard, Devices.

## Build and test

    ./build.sh                                    # out/net9.0 for Jellyfin 10.11, out/net10.0 for Jellyfin 12
    dotnet test tests/Unit
    python3 pack.py v0.1.0                        # the zips of a release, and manifest.json
    node tests/live/install.mjs <manifest address>  # installs from a repository, as an owner does
    tests/live/run.sh                             # needs Docker and Node: every rule, on real throwaway servers of both versions
    node tests/live/page.mjs http://127.0.0.1:18096 out/page     # the owner's page (needs Playwright)

## Licence

The plugin is under the GNU General Public License, version 3 ([LICENSE](LICENSE)). PROTOCOL.md is in the public domain (CC0 1.0), so any app may follow it. The square on the page is drawn by qrcode-generator (MIT, see [NOTICE.md](NOTICE.md)).
