# My Characters

**Who this is for:** a player who wants to look up their own characters on the
web, read another player's build, or keep their own character out of the list.

The shard has a web page with two lists: the characters on your account, and
every player character on the shard with its full skills. You sign in with the
same account you use to play, so there is nothing new to register.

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

## Read another player's build

Under **Who else plays** every player character is listed with its skills, so
you can see how a finished template looks before you train one yourself.

- The list is sorted by total skill points, highest first. The strongest
  characters are at the top, and a character with one trained skill is at the
  bottom.
- Each card shows str, dex, int, kills, guild and every trained skill with its
  exact value, the same detail you see on your own page.
- Type part of a name in the search box and select **Search** to find one
  character. The search keeps names that contain what you typed, in any
  capitalisation.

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
not appear among player characters.

## Turn the page off

The switch is `Enabled` in `Config/MyRunUO.cfg`, and it ships as `True`. With
`Enabled=False`, the page still opens but both of its lists stay empty, and the
two commands are not registered. See [config.md](config.md) for where the file
sits and how a change is picked up.

## Limits

- Only signed-in players can see the page. There is no address that shows a
  character to someone without a game account.
- The list stops at 200 characters, strongest first, and keeps no paging. A
  character with fewer total skill points than the 200th may not be in it, but
  the search still finds nothing above the cap.
- The page reads the shard when you open it or search. It does not update by
  itself; reload it to see a change.
- The order is by total skill points. It does not tell a template from a crafter
  with many cheap skills.

## Need the internals?

`../Engineering/my-characters.md` describes the data rules, the routes, what came over
from RunUO's MyRunUO and what did not, and what was tested.
