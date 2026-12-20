# Discord shard status

**Who this is for:** the person who runs the Discord bot and wants it to answer
`!status` with the shard state.

The shard can answer one web address with a small JSON body: the shard name,
whether it is up, how many players are on, and how long it has been running. A
Discord bot calls that address and turns the answer into a message. The bot
lives in Discord; the shard only answers.

## Turn it on

The switch is in `Config/Discord.cfg` and ships as `Enabled=True`. The token is
not in that file, because the file is tracked by Git and a token written there
would be committed with the source. With no token the address stays closed, so
the next step is the token.

## Set the token

The token is one long random line in a file named `Config/Discord.token`. That
file is not in the repository, and `.gitignore` makes sure it stays out.

### 1. Make the line

One of these, in the shard folder. Any long random text works; 32 to 64
characters is plenty.

With OpenSSL:

```
openssl rand -hex 32 > Config/Discord.token
```

On Windows, in PowerShell, without OpenSSL:

```powershell
$bytes = New-Object byte[] 32
[System.Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
(-join ($bytes | ForEach-Object { $_.ToString('x2') })) | Set-Content -NoNewline Config\Discord.token
```

Any password generator also works: copy one long line of random letters and
digits into a new file `Config/Discord.token`.

### 2. Check the file

The file must sit in the `Config` folder beside `NexusUO.exe`, and hold one line:

- no spaces, no quotes, no `Token=` in front of it;
- blank lines and lines that start with `#` are skipped, so a note above the
  token is fine;
- only the first real line is used.

With a terminal open in the shard folder, this shows the file name and nothing
else, which means Git will not commit it:

```
git check-ignore Config/Discord.token
```

`git status` must not list `Config/Discord.token` either.

### 3. Restart and test

Restart the shard. The console prints one of these:

| Console line | Meaning |
| --- | --- |
| `Discord: status endpoint off.` | `Enabled=False` |
| `Discord: enabled but no token; create Config/Discord.token or set NEXUSUO_DISCORD_TOKEN.` | No token found, so the address stays closed |
| `Discord: status endpoint at /api/discord/status.` | Ready |

Then test the token without the bot. In a terminal:

```
curl -sk -H "X-Discord-Token: YOUR-TOKEN" https://localhost:5001/api/discord/status
```

| Answer | Meaning |
| --- | --- |
| `200` with a JSON body | The token works. Copy the same line into the bot |
| `401` with "This shard does not answer that token." | The file is missing or holds a different line. Changing the token file takes effect on the next request |
| `429` with "Too many wrong tokens. Try again later." | Ten wrong tokens in one minute from that address. Wait a minute and try again |
| `426` with "Use HTTPS on port ..." | You called the plain HTTP port with a token. Use the HTTPS port |

Use the address and port your panel answers on: `https://localhost:5001` on a
local install, or your proxy name for a proxied one.

### 4. Give the token to the bot

Paste the same line into the bot's `.env` as `SHARD_STATUS_TOKEN`. The steps are
under "Make the bot" below.

### Hosted bot: the environment variable

A bot on a host, or a setup that should not keep a secret file, can use the
environment variable `NEXUSUO_DISCORD_TOKEN` instead. The shard reads it first,
so it wins over the file. Restart the shard after changing it.

```
setx NEXUSUO_DISCORD_TOKEN "the-token"
```

That command is for Windows; reopen the terminal afterwards. On Linux, put
`export NEXUSUO_DISCORD_TOKEN="the-token"` in the start script or the service
unit. An environment variable can be read by other processes on the same
machine, which is why the file is the default here.

### Change, rotate or remove the token

- **Change it:** write the new line, then update the bot's `.env` and restart
  the bot. The shard reads the file again when its timestamp changes, so a shard
  restart is not needed for the file. A change to `NEXUSUO_DISCORD_TOKEN` still
  needs a shard restart.
- **Remove it:** delete `Config/Discord.token`. The next request reads the
  missing file and the address closes. The console line about the token is read
  only at start up.
- **Suspect a leak:** make a new line in the file, then restart the bot. The old
  token stops working on the next shard request.

## The address

```
https://YOUR-PANEL/api/discord/status?token=YOUR-TOKEN
```

Use the same address you use for the web panel, so `https://localhost:5001` on a
local install, or your proxy name when the panel sits behind Nginx Proxy Manager.
The address is the same whether or not the panel is over HTTPS; the token travels
in the request, so serve it over HTTPS.

A bot that would rather keep the token out of the URL can send it in a header:

```
X-Discord-Token: YOUR-TOKEN
```

## What comes back

```json
{
  "ok": true,
  "shard": "NexusUO Dev",
  "up": true,
  "playersOnline": 7,
  "uptime": "01.02:03:04",
  "started": "2026-12-09T05:00:00Z",
  "checked": "2026-12-10T07:03:04Z",
  "version": "0.5.0.0"
}
```

| Field | Meaning |
| --- | --- |
| `ok` | `true` when the answer is a real status |
| `shard` | The name from `Config/Server.cfg` |
| `up` | Always `true` in a reply; see below |
| `playersOnline` | Clients connected right now |
| `uptime` | Days, hours, minutes and seconds since the shard started |
| `started` | Start time in UTC |
| `checked` | Time of this answer in UTC |
| `version` | The shard build, for example `0.5.0.0` |

**Up and down.** The shard can only reply while it runs, so a reply means up. A
bot reads down from no reply: a refused connection, a timeout, or a proxy error.
Give the request a short timeout, five seconds is enough on a local network, and
treat a timeout as down.

A wrong or missing token is not "down". It is a `401` reply with a JSON body, so
the bot can say "the shard did not accept my token" instead of "the shard is
down".

## Make the bot

A bot is a small program that stays signed in to Discord and answers when
someone types a slash command such as `/status`. It runs on its own machine, or
on the same machine as the shard, and it only needs to reach the status address.

This page builds one in JavaScript with **Node.js** and the `discord.js`
library. Any language works; the shard only sees one HTTP request.

### 1. Make the application

1. Open <https://discord.com/developers/applications> and select **New
   Application**. The name you choose is the bot's name.
2. On **General Information**, copy the **Application ID**. You need it later.
3. Open **Bot**, select **Reset Token**, and copy the token. Discord shows it
   once. Anyone with it can act as your bot, so treat it like a password.

### 2. Invite the bot to your server

1. Open **OAuth2**, then **URL Generator**.
2. Select the scopes `bot` and `applications.commands`.
3. Under bot permissions, select **Send Messages** and **Use Slash Commands**.
4. Open the generated address and add the bot to your server. You need the
   Manage Server permission there.

`applications.commands` is what allows the slash command to appear. A bot that
was invited without it must be added again with a new invite address.

### 3. Install Node.js

Install Node.js 20 or newer. The current `discord.js` release asks for a newer
version than 20 and refuses to install on an older one; if that happens, install
the current long-term support release from <https://nodejs.org>.

### 4. Make the project

In a new folder, outside the shard folder:

```
npm init -y
npm install discord.js
```

Create a file named `.env` with your own values:

```
DISCORD_TOKEN=paste-the-bot-token-here
CLIENT_ID=paste-the-application-id-here
SHARD_STATUS_URL=https://localhost:5001/api/discord/status
SHARD_STATUS_TOKEN=paste-the-line-from-Config/Discord.token
```

`DISCORD_TOKEN` and `SHARD_STATUS_TOKEN` are different secrets. The first is the
bot's Discord login. The second is what the shard checks. Keep `.env` out of any
repository you publish.

### 5. Register the slash command

Create `deploy-commands.js`. Discord keeps the command list, so this script is
run once, and again only when the command changes:

```js
const { REST, Routes, SlashCommandBuilder } = require('discord.js');

const commands = [
  new SlashCommandBuilder()
    .setName('status')
    .setDescription('Show the shard status')
].map(command => command.toJSON());

const rest = new REST({ version: '10' })
  .setToken(process.env.DISCORD_TOKEN);

(async () => {
  const data = await rest.put(
    Routes.applicationCommands(process.env.CLIENT_ID),
    { body: commands }
  );

  console.log(`Registered ${data.length} command(s).`);
})().catch(error => {
  console.error(error);
  process.exit(1);
});
```

Run it:

```
node --env-file=.env deploy-commands.js
```

A new command can take up to an hour to appear everywhere. It appears at once in
a server, and in a direct message after that delay.

### 6. Run the bot

Create `index.js`. It signs in, waits for `/status`, and asks the shard:

```js
const { Client, Events, GatewayIntentBits } = require('discord.js');

const client = new Client({ intents: [GatewayIntentBits.Guilds] });

client.once(Events.ClientReady, ready => {
  console.log(`Online as ${ready.user.tag}.`);
});

client.on(Events.InteractionCreate, async interaction => {
  if (!interaction.isChatInputCommand() || interaction.commandName !== 'status') {
    return;
  }

  await interaction.deferReply();

  try {
    const response = await fetch(process.env.SHARD_STATUS_URL, {
      headers: { 'X-Discord-Token': process.env.SHARD_STATUS_TOKEN },
      signal: AbortSignal.timeout(5000)
    });

    if (response.status === 401) {
      return interaction.editReply('The shard did not accept the status token.');
    }

    if (!response.ok) {
      return interaction.editReply(`The shard answered ${response.status}.`);
    }

    const status = await response.json();

    await interaction.editReply(
      `${status.shard} is up: ${status.playersOnline} player(s) online, ` +
      `uptime ${status.uptime}.`
    );
  } catch {
    await interaction.editReply('The shard is down, or the bot cannot reach it.');
  }
});

client.login(process.env.DISCORD_TOKEN);
```

Run it:

```
node --env-file=.env index.js
```

Then type `/status` in your server. The bot replies with the shard name, the
player count and the uptime, or says the shard is down.

### 7. Keep it running

The bot is only online while `node` runs. A closed terminal, a sleeping computer
or a reboot stops it. Options, from simple to solid:

- leave it running in a terminal on the shard machine while you test it;
- run it as a Windows scheduled task that starts at logon;
- run it on a small Linux server and keep it alive with `systemd` or `pm2`.

Restart the bot after you change `.env`. Nothing about the bot needs a shard
restart, and nothing about the shard needs a bot restart.

## If it does not work

| What you see | What to check |
| --- | --- |
| Connection refused | The shard is not running, or the port is wrong |
| `401` with "This shard does not answer that token." | `Enabled=True`, `Config/Discord.token` exists and holds one line, the token in the request matches, and the shard was restarted after the change |
| `404` | The path is not `/api/discord/status` |
| `405` | The bot used a method other than `GET` |
| `429` | Ten wrong tokens in one minute from that address. Wait a minute |
| `426` | The bot used the plain HTTP port with a token. Use the HTTPS port |
| Timeout, but the panel opens in a browser | The bot machine cannot reach that address, or a proxy blocks it |
| The bot starts, but `/status` does not appear | Run `deploy-commands.js` again, check `CLIENT_ID`, and check that the bot was invited with `applications.commands` |
| The bot says the shard is down, but the panel opens | `SHARD_STATUS_URL` points at the wrong port or host name, or the shard token does not match |
| `Used disallowed intents` in the bot console | The bot asks for an intent that is off in the Developer Portal. This bot needs only `Guilds`, which is always allowed |

A reply of `{"ok":false,...}` always has a plain `error` text. Show it in the
Discord channel during setup; it names the cause.

## Limits

- The endpoint reports only the shard total. There is no per-faction, per-tag or
  per-player list, and no player names.
- The token file is read again when its timestamp changes. A change to the
  environment variable still needs a shard restart (the process reads its own
  copy of the environment).
- A wrong token is counted per address: ten wrong tokens in one minute answer
  `429` for the rest of that minute. A good token clears the count.
- Nothing is posted to Discord by the shard. If you want a "shard is up" message
  in a channel, the bot sends it when its own poll succeeds.

## Need the internals?

`../Engineering/discord-status.md` describes the endpoint, the token check, the
decisions behind it and what was tested.
