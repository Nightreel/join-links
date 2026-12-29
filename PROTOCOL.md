# Join links, version 1

A join link names a media server and carries a one-time ticket. An app that opens it can add the server and sign one person in, without anyone typing an address or a password. Any app and any server may use this.

This document (not the plugin's code) is dedicated to the public domain under CC0 1.0: https://creativecommons.org/publicdomain/zero/1.0/

## The link

    <page>#/join/1/<kind>/<server id>/<name>/<address>/<ticket>

| Part | What it is |
| --- | --- |
| page | an https page of an app that reads these links, for example `https://go.nightreel.ca/`. Everything secret stands after `#`, which a browser does not send to the page's website |
| 1 | the version of this document |
| kind | `j` = Jellyfin. No other kind is defined yet |
| server id | the `Id` of `/System/Info/Public` |
| name | the server's name, or `-` for none; at most 60 characters. Anyone can write anything here: show the address with it |
| address | the server's address: `https://`, or `http://` only with a home network's number (10.x, 172.16-31.x, 192.168.x, the IPv6 equivalents) or a `.local` name. No user name, `?` or `#` |
| ticket | 22 characters of base64url (`A-Z a-z 0-9 - _`): 128 random bits |

Each part is percent-encoded (`!`, `'`, `(`, `)` and `*` too). From the first `/` after `#` to the end there are at most 399 characters. A reader treats a link with an unknown version, an unknown kind, or a part too many or too few as no link at all.

## Using a link

1. **Show it first.** Show the server's name and address, and wait for the person's tap. Say that the link signs them in to the account its maker chose, and after signing in show which one. Before the tap, send nothing to the server: apps that preview links, and people who only look, must not use a link up.
2. On the tap, ask `GET <address>/System/Info/Public`. If its `Id` is not the link's server id, stop: do not send the ticket.
3. Start Quick Connect as always: `POST <address>/QuickConnect/Initiate`, with the `Authorization: MediaBrowser Client=…, Device=…, DeviceId=…, Version=…` header and no token. Keep the `Secret`. The `Code` is not needed and need not be shown.
4. Send the ticket and that `Secret`, with the same header (same `DeviceId`, no token):

       POST <address>/JoinLinks/v1/redeem
       Content-Type: application/json

       {"ticket": "…22 characters…", "secret": "…the Secret of step 3…"}

5. On `202`, ask `GET <address>/QuickConnect/Connect?secret=…` until `Authenticated` is true, for up to 2 minutes (a server may need a moment), then sign in with `POST <address>/Users/AuthenticateWithQuickConnect`.

| Answer | `reason` | Meaning |
| --- | --- | --- |
| 202 | | accepted. The body holds nothing to use |
| 410 | `link` | this link does not work: unknown, used, ended, cancelled, or not allowed for its account. A server does not say which |
| 409 | `quickConnectOff` | the server's owner has switched Quick Connect off. The link is not used up |
| 403 | `notNow` | the account may not be used at this hour or from this network. Not used up |
| 403 | `account` | the account has too many devices signed in, or may not use this one. Not used up |
| 400 | `quickConnect` | the server does not know this Quick Connect request, or another `DeviceId` started it: start again at step 3. Not used up |
| 400, 413, 415 | `request` or none | the request is not as above |
| 503 | `busy` | another request for this link has not ended yet: ask again in a moment |
| 503 | `file` | the server cannot read or write its links. Its owner has to look |
| 404 | | this server has no join links |

Other answers mean the server failed. If no answer came, send the same ticket and the same `Secret` again: a server answers `202` again for the request that used the link, and signs in nobody else. So an app keeps the `Secret` until it is signed in or told to start again, also when the person has to tap once more. After a failure of the server the link may be used up.

An app keeps the ticket out of its logs, its history and its address bar, and forgets it once it is used.

## For a server

- A ticket approves one Quick Connect request, never a second. Use it up before you approve, one request at a time, and give it back only if nobody was signed in. Keep only its hash. Give it an end, and let the owner cancel it.
- Take the request from its `Secret`, and approve it only if the `DeviceId` that started it is the one that sends the ticket. Do not accept a code: a code is shown on screens, so it could be somebody else's. (`GET /QuickConnect/Connect?secret=…` answers the request's `Code` and `DeviceId`.)
- Never let a link sign in an administrator or an account that is switched off. Ask again right before the approval: accounts change.
- The answer never holds a key. The app gets its sign-in from Quick Connect, so a stolen answer is worth nothing.
- Answer `410` in the same way for every reason. Do not lock out after wrong tickets: 128 bits cannot be guessed, and a lock would let a stranger keep the real person out.
- Never log a ticket or a `Secret`.

## What a link cannot do

Whoever opens a link first gets in as that person, so send it only to them. If a link that was not used by the right person says it has been used, the owner sees when, and what the device calls itself, and removes that device from the server.
