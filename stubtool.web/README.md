# stubtool.web

A web editor for stubtool's symbol database (`jsons/orbis455.json` in [OpenOrbis/stool](https://github.com/OpenOrbis/stool)).
Sign in with GitHub, browse and edit modules, libraries and symbols, review every change you made, and open a pull
request with them, without cloning the repository or hand-editing a 12 MB json file.

- [How it works](#how-it-works)
- [Why GitHub sign-in (OAuth) is needed](#why-github-sign-in-oauth-is-needed)
- [What we store (nothing)](#what-we-store-nothing)
- [Configuration](#configuration)
- [Deploying with Docker](#deploying-with-docker)
- [Deploying with Portainer](#deploying-with-portainer)
- [nginx reverse proxy](#nginx-reverse-proxy)
- [Local development](#local-development)
- [Limitations](#limitations)

## How it works

1. **Sign in.** You sign in with your GitHub account (see [below](#why-github-sign-in-oauth-is-needed) for why).
2. **Load.** The app looks up the latest commit on the configured branch and downloads the json file at that commit
   using your GitHub access. The commit is remembered so your pull request is based on exactly what you edited.
3. **Edit.** The editor works directly on the json and knows every field stubtool's model supports:
   - **Modules:** `Name`, `FileName`, `MinVersion`, `MaxVersion`, `Libraries`, `Definitions`
   - **Libraries:** `Name`, `SemVer`, `Exported`, `Brief`, `Description`, `Symbols`
   - **Symbols** (`Function`, `Data`, `Tls`, `Struct`): `Id` (`HexId` follows it automatically), `EncodedId`, `Name`,
     `Description`, `MinVer`, `MaxVer`, plus each kind's own fields: return type and arguments for functions, value
     type for data, and members, base struct, packing, alignment and size for structs.
   - **Definitions** (nested): `Name`, `Description`, `ValueType`, `DefinitionType`, `EmitTypedef`, `Children`.

   Enum fields (`SymbolType`, `StructType`, `DefinitionType`) are dropdowns using stubtool's own names
   (`Editing/StubtoolEnums.cs` mirrors `stubtool/Stubs`). Arbitrary values are rejected. Version fields and numbers
   are validated. New symbols get their `EncodedId` (NID) computed from the name, and the editor shows whether an
   existing NID matches its name.

   Browse with three linked lists (module → library → symbol) or switch to **Tree view**. Both have filters by
   name or NID.
4. **Track changes.** Every edit shows up in the change list and the field is highlighted. Click a change to jump
   to it, revert it alone, or **Revert all**. Repeated edits to one field merge into a single change, and setting a
   field back to its original value removes the change. Reverting an addition also discards edits made inside it.
5. **Open a pull request.** Enter a title, the firmware and a description. The app then:
   1. commits the updated file on top of the commit you loaded, in a new branch
      (`stubtool-web/<firmware>-<timestamp>`). If you can push to the repository, the branch goes there. Otherwise
      the repository is forked to your account (or your existing fork is reused) and the branch goes there.
   2. opens the pull request against the configured branch, with the firmware, your description and a list of all
      changes in the body.

**Small diffs.** stubtool writes the json with `System.Text.Json` (indented, default escaping). The editor writes it
back the same way, except that any value you didn't change is copied out exactly as it was in the original file
(including hand edits such as an unescaped `'`). An untouched file is saved byte-for-byte identical, so a pull
request only shows the lines you actually changed.

### Project layout

| Path | What it is |
|---|---|
| `Program.cs` | Startup: GitHub sign-in, reverse proxy support, services |
| `Editing/Schema.cs` | Editable fields of each json object, in stubtool's property order |
| `Editing/StubtoolEnums.cs` | Mirrors of stubtool's enums, keep in step with `stubtool/Stubs` |
| `Editing/ChangeTracker.cs` | Applies edits, records them, reverts them |
| `Editing/JsonFileWriter.cs` | Writes the json in stubtool's format, keeping unedited values verbatim |
| `Editing/EditorSession.cs` | A user's in-memory working copy, and the store that holds them |
| `Editing/Nid.cs` | NID encoding, same as stubtool's `Utils.EncodeName` |
| `GitHub/GitHubRepositoryClient.cs` | Downloads the file, forks, commits and opens the pull request |
| `Components/Editor/` | The editor UI (`JsonEditor`, `ObjectEditor`) |

## Why GitHub sign-in (OAuth) is needed

The app does everything **as you**, using GitHub's standard OAuth sign-in:

- **Reading the file.** `OpenOrbis/stool` is a private repository. Only people with access can read it, so the app
  has to ask GitHub on your behalf. If your account can't see the repository, the app can't either.
- **Opening the pull request.** The fork, branch, commit and pull request are created under your account. Your
  name is on the PR and the commit, and reviewers see who proposed what. There is no shared bot account, and nobody
  gets more access through this site than they already have on GitHub.
- **Why the `repo` scope.** GitHub OAuth apps can't be limited to one repository. Reading a private repository and
  creating forks, branches and pull requests requires the `repo` scope, so the sign-in page asks for it.

You can revoke the app's access at any time in GitHub under **Settings → Applications → Authorized OAuth Apps**.
Revoking it ends the app's access at once.

## What we store (nothing)

stubtool.web has **no database and writes no user data to disk**:

- **Your GitHub token** is kept in your own browser, inside the sign-in cookie, encrypted by the server. It is not
  saved on the server. Signing out deletes the cookie.
- **The json and your edits** are an in-memory working copy while you edit, so a page reload doesn't lose your
  work. They are never written to disk. They are dropped when you click **Reload from GitHub**, after 12 hours of
  inactivity, or when the app restarts. Anything you want to keep must go into a pull request.
- **Logs.** The app doesn't log tokens, file contents or your edits. Only ASP.NET Core's standard framework logging
  runs (startup, warnings and errors).
- **The one thing on disk** is the data protection key ring in `/data/keys`. These are random encryption keys used
  to encrypt the sign-in cookie. They contain no user information. Keeping them on a volume means users stay signed
  in across restarts. Delete them and everyone just has to sign in again.

Everything you submit ends up on GitHub, in the fork/branch and pull request you create, under your account.

## Configuration

Settings come from `appsettings.json` and can all be overridden with environment variables. Use `__` (two
underscores) for nesting, e.g. `Repository:Owner` → `Repository__Owner`.

| Environment variable | Default | Description |
|---|---|---|
| `GitHub__ClientId` | **required** | Client ID of your GitHub OAuth app. The app won't start without it. |
| `GitHub__ClientSecret` | **required** | Client secret of your GitHub OAuth app. The app won't start without it. |
| `Repository__Owner` | `OpenOrbis` | Owner (user or organisation) of the repository to edit |
| `Repository__Name` | `stool` | Repository name |
| `Repository__Branch` | `master` | Branch the json is read from and pull requests target |
| `Repository__Path` | `jsons/orbis455.json` | Path of the json file in the repository |
| `Repository__Firmware` | `4.55` | Firmware pre-filled in the pull request form |
| `ReverseProxy__Enabled` | `false` | Set to `true` behind a reverse proxy that terminates TLS (nginx), so the app uses the `X-Forwarded-Proto`/`X-Forwarded-Host` headers for the GitHub callback URL |
| `PathBase` | `/` | Sub-path the site is served under, e.g. `/stubtool` for `https://host/stubtool/`. The reverse proxy must forward the prefix unchanged ([nginx example](#serving-under-a-sub-path)). The GitHub callback URL becomes `https://host<PathBase>/signin-github`. |
| `DataProtection__KeysPath` | `/data/keys` in Docker | Directory for the cookie encryption keys. Put it on a volume. If unset (outside Docker), ASP.NET Core's default location is used. |
| `ASPNETCORE_HTTP_PORTS` | `8080` in Docker | Port the app listens on |
| `Logging__LogLevel__Default` | `Information` | `Trace`, `Debug`, `Information`, `Warning` or `Error` |

### Creating the GitHub OAuth app

1. On GitHub, go to **Settings → Developer settings → OAuth Apps → New OAuth App**. For an app owned by the
   organisation, use the organisation's settings instead.
2. **Homepage URL:** `https://stubtool.example.com` (your public address)
3. **Authorization callback URL:** `https://stubtool.example.com/signin-github`. With a `PathBase`, the path base
   goes before `/signin-github`, e.g. `https://example.com/stubtool/signin-github` for `PathBase=/stubtool`.
4. Create it, then copy the **Client ID** and generate a **Client secret**.

If the organisation restricts third-party OAuth apps, an organisation owner has to approve the app before members
can load the private repository through it.

## Deploying with Docker

The image is built from `stubtool.web/` (the Dockerfile only needs this directory). It runs as a non-root user,
listens on port 8080 and keeps its cookie keys in `/data/keys`.

```sh
# 1. Get the source on the Docker host (the repository is private, so use an account with access)
git clone git@github.com:OpenOrbis/stool.git
cd stool/stubtool.web

# 2. Build the image
docker build -t stubtool-web:latest .

# 3. Run it (published on localhost only, nginx proxies to it)
docker run -d --name stubtool-web --restart unless-stopped \
  -p 127.0.0.1:8080:8080 \
  -e GitHub__ClientId=<client id> \
  -e GitHub__ClientSecret=<client secret> \
  -e ReverseProxy__Enabled=true \
  -v stubtool-web-keys:/data/keys \
  stubtool-web:latest
# To serve it under a sub-path such as https://example.com/stubtool/, add:  -e PathBase=/stubtool

# 4. Check it started
docker logs stubtool-web
```

If the build machine isn't the Docker host, build there and copy the image over SSH:

```sh
docker build -t stubtool-web:latest .
docker save stubtool-web:latest | ssh user@docker-host docker load
```

**Updating:**

```sh
cd stool && git pull
cd stubtool.web && docker build -t stubtool-web:latest .
docker rm -f stubtool-web
# then run the same `docker run` command as above (the keys volume keeps everyone signed in)
```

### docker compose

`docker-compose.yml` in this directory, with every setting labelled:

```yaml
services:
  stubtool-web:
    image: stubtool-web:latest
    restart: unless-stopped
    environment:
      # --- GitHub OAuth app (required) ---
      # Client ID of the GitHub OAuth app. Its callback URL must be https://<your domain>/signin-github
      GitHub__ClientId: ${GITHUB_CLIENT_ID:?Set GITHUB_CLIENT_ID}
      # Client secret of the same OAuth app
      GitHub__ClientSecret: ${GITHUB_CLIENT_SECRET:?Set GITHUB_CLIENT_SECRET}

      # --- Repository being edited ---
      # Owner (user or organisation) of the repository
      Repository__Owner: OpenOrbis
      # Repository name
      Repository__Name: stool
      # Branch the json is read from and pull requests are opened against
      Repository__Branch: master
      # Path of the json file inside the repository
      Repository__Path: jsons/orbis455.json
      # Firmware pre-filled in the pull request form
      Repository__Firmware: "4.55"

      # --- Hosting ---
      # true when running behind a reverse proxy that terminates TLS (nginx). The app then trusts the
      # X-Forwarded-Proto/Host headers so the GitHub callback url is the public https address.
      ReverseProxy__Enabled: "true"
      # Sub-path the site is served under: / for https://host/, /stubtool for https://host/stubtool/.
      # The proxy must forward the prefix unchanged. Changes the GitHub callback URL to https://host<PathBase>/signin-github
      PathBase: /
      # Port the app listens on inside the container
      ASPNETCORE_HTTP_PORTS: "8080"
      # Where the keys that encrypt the sign-in cookie are kept, must be on the volume below
      DataProtection__KeysPath: /data/keys
      # Log level: Trace, Debug, Information, Warning, Error
      Logging__LogLevel__Default: Information
    ports:
      - "127.0.0.1:8080:8080"
    volumes:
      # Cookie encryption keys, keeps users signed in across restarts and updates. No user data is stored here.
      - stubtool-web-keys:/data/keys

volumes:
  stubtool-web-keys:
```

The two secrets come from the environment, so they never have to be written into the compose file. Put them in a
`.env` file next to `docker-compose.yml` (and keep it out of git):

```sh
GITHUB_CLIENT_ID=<client id>
GITHUB_CLIENT_SECRET=<client secret>
```

```sh
docker build -t stubtool-web:latest .
docker compose up -d
docker compose logs -f
```

Compose refuses to start if either secret is missing.

## Deploying with Portainer

Portainer deploys the stack. The image is built on the Docker host from the command line, so no registry is needed.

1. **Build the image on the Docker host** Portainer manages (see [Deploying with Docker](#deploying-with-docker),
   steps 1–2): `docker build -t stubtool-web:latest .`
2. In Portainer, open **Stacks → Add stack**, name it `stubtool-web`, and choose **Web editor**.
3. Paste the contents of `docker-compose.yml`.
4. Under **Environment variables**, add `GITHUB_CLIENT_ID` and `GITHUB_CLIENT_SECRET` with your OAuth app's values.
   To serve the site under a sub-path, change `PathBase: /` in the pasted stack (e.g. `PathBase: /stubtool`).
5. Click **Deploy the stack**. Check the container's logs in Portainer: it exits right away with
   `GitHub:ClientId is not configured.` if a secret is missing.
6. Set up [nginx](#nginx-reverse-proxy) to proxy your domain to `127.0.0.1:8080`.

**Updating:** rebuild the image on the host (`git pull && docker build -t stubtool-web:latest .`), then in Portainer
open the stack and click **Update the stack**. Leave "Re-pull image" off, since the image is local. The
`stubtool-web-keys` volume keeps everyone signed in.

## nginx reverse proxy

nginx terminates TLS and forwards to the container. The editor is a Blazor Server app that talks to the server over
a **WebSocket**, so the `Upgrade`/`Connection` headers and long timeouts are required. Without them the editor
won't load past the spinner, or it disconnects after a minute of inactivity.

```nginx
# Goes in the http block (e.g. /etc/nginx/conf.d/stubtool-web.conf)
map $http_upgrade $connection_upgrade {
    default upgrade;
    ''      close;
}

server {
    listen 80;
    server_name stubtool.example.com;
    return 301 https://$host$request_uri;
}

server {
    listen 443 ssl;
    http2 on;  # nginx older than 1.25.1: remove this line and use "listen 443 ssl http2;"
    server_name stubtool.example.com;

    ssl_certificate     /etc/letsencrypt/live/stubtool.example.com/fullchain.pem;
    ssl_certificate_key /etc/letsencrypt/live/stubtool.example.com/privkey.pem;

    location / {
        proxy_pass http://127.0.0.1:8080;
        proxy_http_version 1.1;

        # WebSockets for the Blazor Server connection
        proxy_set_header Upgrade $http_upgrade;
        proxy_set_header Connection $connection_upgrade;

        # Lets the app build the public https callback url for GitHub (needs ReverseProxy__Enabled=true)
        proxy_set_header Host $host;
        proxy_set_header X-Forwarded-For $proxy_add_x_forwarded_for;
        proxy_set_header X-Forwarded-Proto $scheme;
        proxy_set_header X-Forwarded-Host $host;

        # Keep idle editor connections open
        proxy_read_timeout 1h;
        proxy_send_timeout 1h;
    }
}
```

```sh
sudo nginx -t && sudo systemctl reload nginx
```

### Serving under a sub-path

To serve the editor at `https://example.com/stubtool/` alongside other sites, set `PathBase=/stubtool` and
proxy only that path. The `proxy_pass` URL must have **no path after the port**, so nginx forwards `/stubtool/...`
unchanged and the app strips the prefix itself. With `proxy_pass http://127.0.0.1:8080/;` (trailing slash) nginx
would remove the prefix, and links, the editor connection and sign-in would break.

```nginx
# Inside the existing server { } block for example.com
location = /stubtool {
    return 301 /stubtool/;
}

location /stubtool/ {
    proxy_pass http://127.0.0.1:8080;
    proxy_http_version 1.1;

    proxy_set_header Upgrade $http_upgrade;
    proxy_set_header Connection $connection_upgrade;

    proxy_set_header Host $host;
    proxy_set_header X-Forwarded-For $proxy_add_x_forwarded_for;
    proxy_set_header X-Forwarded-Proto $scheme;
    proxy_set_header X-Forwarded-Host $host;

    proxy_read_timeout 1h;
    proxy_send_timeout 1h;
}
```

The `map $http_upgrade $connection_upgrade` block from above is still needed in the `http` block. The GitHub OAuth
app's callback URL must then be `https://example.com/stubtool/signin-github`.

If nginx runs in a container rather than on the host, put it on the same Docker network as `stubtool-web`, use
`proxy_pass http://stubtool-web:8080;`, and drop the `ports:` mapping from the compose file.

## Local development

```sh
cd stubtool.web
dotnet user-secrets set GitHub:ClientId <client id>
dotnet user-secrets set GitHub:ClientSecret <client secret>
dotnet run --launch-profile http
```

Use a separate OAuth app for development, with callback URL `http://localhost:5298/signin-github`. User secrets are
only loaded in the Development environment and are stored outside the repository.

## Limitations

- **Run a single instance.** Working copies live in the server's memory, and Blazor Server connections are tied to
  the instance that served them. Don't scale it out behind a load balancer.
- **Restarting drops unsaved work.** Users stay signed in (thanks to the keys volume), but anything not yet in a
  pull request is gone.
- **Memory.** Each active user holds their own copy of the json (tens of MB once browsed). Copies are dropped after
  12 hours idle.
- **Two tabs, one copy.** Tabs signed in as the same GitHub user share one working copy, with no locking between
  them.
- **Forking private repositories** has to be allowed by the organisation for contributors without push access.
  Otherwise creating the pull request fails with GitHub's error message.