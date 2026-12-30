# Rabbid Lab

Rabbid Lab is a self-hosted homelab dashboard. It runs as a Windows service or in a Docker container and is used
through a web UI.

New builds come out on the Dev channel first.

What changed in each version: [CHANGELOG.md](CHANGELOG.md).

## Features

- Sign-in with a local account, Active Directory, Microsoft 365 or Google, with codes from an authenticator app, and roles that allow exactly the parts of Rabbid Lab you pick
- Devices: every computer with the Rabbid Lab client, installed by hand, with Group Policy or with Intune
- Jobs, workflows and scripts: work that runs on computers now, on a schedule or when something happens, such as a new computer being approved
- Imaging: boot media, and Windows images installed on new computers and on ones you already have
- Network: the devices that answer on the ranges you scan, and whether Rabbid Lab manages them
- Active Directory: users, groups and computers, with views for what needs a look and CSV export, Group Policy and domain health
- Microsoft cloud: Entra ID, Exchange, Microsoft 365 and Azure
- Local accounts: the Windows accounts on the server and every device
- Links: the sites in your lab with their icons, IPs and whether they're up
- Sensors: checks on a timer (ping, port, web page, DNS, certificate, server hardware, storage, VMware, UniFi, SNMP, Windows services, disk space)
- Alerts by email, Discord, Teams, Slack, ntfy or a webhook, with quiet hours
- Bots for Discord, Slack and Teams
- Connected apps: accounts and access in Google Workspace, in apps with SCIM 2.0, and in others through a PowerShell script
- Windows installer: service, HTTPS (self-signed or your own certificate), firewall rule, a Start menu and a desktop shortcut, silent install
- Docker image for x64 and ARM
- Automatic updates from GitHub Releases, verified with a release signature
- Activity: every job, sign-in, change and event in one list

## Installation

1. Download `RabbidLab-Setup-<version>.exe` from the [latest release](https://github.com/Rabbid85/rabbidlab/releases/latest).
2. Run it.
3. Open `https://localhost:8420`.

Running the installer again updates Rabbid Lab and keeps its settings. Uninstall from Settings > Apps.

### First-time setup

The first person to open Rabbid Lab makes the administrator account. On the server itself (`https://localhost:8420`) that just works. From any other computer it asks for a setup code first, so nobody else on the network can claim a console that isn't set up yet. The code is:

- in `setup-code.txt` in the data folder (`C:\ProgramData\Rabbid Lab` on Windows, `/data` in Docker),
- in the server's log from when it started (`docker logs rabbidlab`),
- printed by `RabbidLab.Server --setup-code` (in Docker: `docker exec rabbidlab dotnet RabbidLab.Server.dll --setup-code`).

It stops working once Rabbid Lab is set up.

### HTTPS

Rabbid Lab won't take a password over plain HTTP from another computer, so your password and session never cross the network unencrypted. Signing in on the server itself works either way.

- **Windows:** pick a certificate in Setup (self-signed or your own). If you picked "Do not use HTTPS", run Setup again and pick one.
- **Docker:** the container serves plain HTTP on port 8420. Put a reverse proxy that does HTTPS in front of it (Caddy, nginx, Traefik) and set `Proxy__Trusted` to the proxy's address or network, such as `172.16.0.0/12`. Rabbid Lab only believes `X-Forwarded-Proto` from proxies listed there, and from the machine it runs on.
- **No HTTPS at all:** set `AllowPlainHttp` to `true` (in `console.json`, or as an environment variable). Passwords then cross the network unencrypted, so only do this on a network you trust completely. The sign-in page warns about it.
- **A proxy or tunnel on the same machine as Rabbid Lab:** someone signing in on the server itself is never locked out, and Rabbid Lab tells them apart from people coming through a proxy by what the request looks like. If your proxy passes requests on without `X-Forwarded-For` and you want to be sure, set `Proxy:SameComputer` to `true` (`Proxy__SameComputer=true` as an environment variable). Then nobody counts as the server itself, and `--unlock` is the way back in.
- **Only your own names:** to answer only for the names you open the console by, set `AllowedHosts` in `console.json`, such as `"AllowedHosts": "localhost;lab.example.com"`. Anything else gets a 400.

The client on each computer is locked to its server, so uninstall it from Devices before you remove the server. If the server is already gone, run [Tools/Remove-RabbidLabClient.ps1](Tools/Remove-RabbidLabClient.ps1) on the computer as administrator. It also takes `-ComputerName` for many at once, and works as a Group Policy startup script for the ones that are off.

## How releases are built

Releases are built from this repository on the maintainer's PC and uploaded here. Nothing is built on GitHub. The installers aren't code-signed yet, so Windows may warn the first time you run one. Each release does carry Rabbid Lab's own signature, and the built-in updater checks it before installing anything.

## Imaging

Imaging can make a USB drive, an ISO file or a boot image that starts a new computer and connects it to your server. It needs Rabbid Lab on Windows with HTTPS, and Microsoft's Windows ADK with the Windows PE add-on, which Imaging downloads from Microsoft and installs when you ask it to. A computer started from it waits under **New computers**, and nothing on it is changed until someone approves it and picks its setup. Then its disk is erased, and it gets the image of the setup, its name, the client and the steps of the setup.

Under **Images**, Imaging captures Windows from a reference computer: a job runs Sysprep on it, it restarts once into Windows PE, and its drive is saved as a WIM file on the server or a share. Sysprep resets that computer, so use a virtual machine. **Reimage computers**, on a setup, makes a job that installs an image on computers that already have the client. Installing images has not been tested on a real computer yet: try it on a spare one first. The computer is not joined to a domain.

## Bots

The Bots page runs your own Discord, Slack and Teams bots on the server. A bot posts in the channels you pick when a job, workflow or alert changes, and can post what it does itself. A Discord bot also keeps the rules post, posts who joins and leaves, bans or kicks whoever posts in a honeypot channel, and answers /ban, /unban, /kick, /timeout and /clear. Tokens and webhook addresses are stored encrypted.

## Privacy

Rabbid Lab doesn't send data anywhere you haven't told it to. By itself it asks the internet only for these:

- **Updates.** It asks [GitHub](https://github.com/Rabbid85/rabbidlab/releases) for the latest release when it starts, every 12 hours, when you click **Check for updates**, when somebody opens the console or its sign-in page, and every 5 minutes while one of them stays open (every minute on the Dev channel). Setup checks once when it opens.
- **Icons.** When a public site on Links has no icon of its own, Rabbid Lab asks DuckDuckGo's icon service (`icons.duckduckgo.com`), which tells them the name of that site. It never asks about a site inside your network. Admin portals asks each portal on it for its icon, about once a month.

Nothing else about you or your network is sent, only what any web request includes: your IP address and a `RabbidLab/<version>` user agent (`RabbidLab-Setup/<version>` for Setup).

## License

[MIT](LICENSE)
