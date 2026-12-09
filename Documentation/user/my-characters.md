# My Characters

**Who this is for:** a player who wants to look up their characters on the web,
or who wants to show a character to other players.

The shard has a web page with two lists: the characters on your account, and the
characters other players chose to show. You sign in with the same account you
use to play, so there is nothing new to register.

## Open the page

1. Open the shard's web address in a browser, for example
   `https://localhost:5001` on your own machine.
2. Sign in with your game account name and password.
3. Select **My Characters** in the sidebar, under **Hello World**.

## Your characters

Every character on the account is listed, whether or not it is shown to other
players. Each card shows:

- name, title and guild;
- strength, dexterity, intelligence and your kill count;
- every skill you have trained, with its exact value;
- whether the character is online right now.

A character with no trained skill shows no skill table.

## Show or hide a character

New characters are private: only you see them on this page. To show one to other
players, type this in the game client, playing that character:

```
[PublicChar
```

The character then appears under **Who else plays**, and any signed-in player can
open it. Its card in that list shows the name, title, guild, stats and its three
best skills at a rough level, rounded down to the nearest ten. Opening the
character shows every skill at its exact value.

To hide it again:

```
[PrivateChar
```

The character leaves the list at once. You still see it on your own page.

**Staff characters are never listed**, even with `[PublicChar` set, so a staff
member's test character does not appear among player characters.

## Search

Type part of a name in the search box and select **Search**. The list keeps the
characters whose name contains what you typed, in any capitalisation, sorted by
name.

## Turn the page off

The switch is `Enabled` in `Config/MyRunUO.cfg`, and it ships as `True`. With
`Enabled=False`, the page and its data answer nothing, and the two commands are
not registered. See [config.md](config.md) for where the file sits and how a
change is picked up.

## Limits

- Only signed-in players can see the page. There is no address that shows a
  character to someone without an account.
- The list stops at 200 characters and sorts by name. On a very busy shard, a
  name near the end of the alphabet may not be in it.
- The page reads the shard when you open or search it. It does not update by
  itself; reload it to see a change.

## Need the internals?

`../Engineering/my-characters.md` describes the data rules, the routes, what came over
from RunUO's MyRunUO and what did not, and what was tested.
