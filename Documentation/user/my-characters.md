# My NexusUO

**Who this is for:** a player who wants to look up their own characters on the
web, read another player's build, or keep their own character out of the list.

The shard has a web page that opens on the characters on your account. Each one
is a small card; click a card to open its full profile and paper doll. A search
box finds other players by character name, guild name or guild abbreviation. You
sign in with the same account you use to play, so there is nothing new to
register.

## Open the page

1. Open the shard's web address in a browser, for example
   `https://localhost:5001` on your own machine.
2. Sign in with your game account name and password.
3. Select **My NexusUO** in the sidebar, under **Hello World**.

## Your characters

Only the characters on your account are shown when the page opens. Every
character on the account appears as a small card, whether or not it is shown to
other players. Each small card shows:

- the character's name;
- the character's title, if it has one;
- the guild name and abbreviation, if the character is in a guild.

Click a small card to open its detail card. The detail card loads:

- whether the character is online right now;
- the account visibility line, if it is your character;
- name, title and guild;
- strength, dexterity, intelligence, kills and deaths;
- how long you have played that character and how old the account is;
- how much you played on each of the last 7 recorded UTC days;
- when the character was last online;
- every skill with a value of 0.1 or higher, with its exact value and without
  racial bonuses such as a Human's Jack of All Trades;
- a paper doll of the character with its current equipment.

The character information is on the left. The paper doll is opposite it on the
right, and the dialog keeps equal buffer space on both sides of the content.

Close the detail card with its **×** button, by clicking outside it, or with
Escape. A character with no skill at 0.1 or higher shows no skill table. Last-online
times use your browser's local time. While the character is in the world, the
detail card says **Online now** instead of a past time. Daily play time is added
at each shard save while the character is online and when the character logs
out, and uses UTC dates. The paper doll is built from
the same game art the client uses; if that art is unavailable, the detail card
says **Paper doll unavailable**.

## Search for another player's build

Under **Who else plays**, type in the search box and select **Search**. You can
search by character name, guild name or guild abbreviation, in any
capitalisation:

- a character name search finds every listed character whose name contains
  what you typed;
- a guild name or guild abbreviation search returns every listed member of that
  guild;
- an empty search shows all listed characters, strongest first.

When a guild name or abbreviation matches your search, a full-width guild card
appears below the search box and above the result cards. It shows the guild
name. If the guild leader set a website in the guild gump, the card also shows
a link to it; select the link to open it in a new tab. A blank search does not
show guild cards.

Search results are small cards with name, title and guild. Click a result to
open its detail card and paper doll, with the same full skills and history you
see for your own characters.

- Results are sorted by total skill points, highest first. The strongest
  characters are at the top, and a character with fewer or lower skills is
  lower down.
- A search starts again from the first page.
- The list shows 200 characters at a time. Press **Show more characters** to
  add the next 200. The line under the list says how many are shown out of the
  total.
- Characters hidden with `[PrivateChar` and staff characters are never returned
  by the search.

## Hide a character

Every character is in the list by default. To take one out, play that character
and type:

```
[PrivateChar
```

The character leaves the list at once. You still see it on your own page, and
the visibility line on your card says that other players cannot see it.

To put it back:

```
[PublicChar
```

**Staff characters are never listed**, so a staff member's test character does
not appear among player characters. On a staff character, both `[PrivateChar`
and `[PublicChar` reply that staff characters are never listed.

## Turn the page off

The switch is `Enabled` in `Config/MyRunUO.cfg`, and it ships as `True`. With
`Enabled=False`, the page still opens but both of its lists stay empty, and the
two commands are not registered. See [config.md](config.md) for where the file
sits and how a change is picked up.

## Limits

- Only signed-in players can see the page. There is no address that shows a
  character to someone without a game account.
- Search results load 200 characters at a time, strongest first. A character
  far down the results needs one or more presses of **Show more characters**
  before it appears, or a narrower search by name or guild.
- The page reads the shard when you open it, search, or open a character card.
  It does not update by itself; reload it to see a change.
- The order is by total skill points. It does not tell a template from a crafter
  with many cheap skills.
- Paper dolls need the local client art files (gumps, tiledata and hues); on a
  host without that art the detail card shows **Paper doll unavailable** instead.

## Need the internals?

`../Engineering/my-characters.md` describes the data rules, the routes, what came over
from RunUO's MyRunUO and what did not, and what was tested.
