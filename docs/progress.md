# Quests, experience, inventory and your shop

## Quests

The **Quests** panel keeps your bounty, society task and quests in one place, with how far along each one is. Click an entry for its details, in the game's own words. New quests you can take are listed under **Available**, with a button to accept them.

### Voln favor

If you're in the Order of Voln, the panel also shows how much favor your next step still takes, and about how many undead that is, solo or in a group. After you've hunted a while, it uses your own pace.

The game only tells how far along you are when you log in, in steps of 10%. In between, Ironmantle moves the bar itself with every undead you release. In a group that is an estimate, and it gets better as it learns your usual part. Your next login corrects it, and so does praying in a Voln monastery.

## Experience

The **Exp** panel shows your level, your training points and your experience.

- **Exp/Min** covers the last 10 minutes.
- **Exp This Session** counts from when you logged in.

Both count experience you've absorbed, Ascension included. Type `ASCENSION EXP` once, and the panel shows only the bars your experience goes to.

You can also set your skill goals from here. It opens the game's page in your browser.

## Your inventory

*From version 1.2.11.* **Menu > Inventory** opens a window with everything in the containers you carry. So does typing `!im inventory`, or `!im inv`, which you can put on a [key](customize.md#key-bindings) or an [action button](hunting.md#action-buttons).

![The Inventory window](images/inventory.png)

- **Find things.** Type part of a name or a category, such as `gems`, or pick one category or one container.
- **Fold a container** by clicking its name. **Collapse all** leaves only the containers.
- **Tick** what you want to handle. A container's box ticks everything in it that the search finds, and the box above the list does that for all containers. Ticks stay when you search for something else.
- **Take part of a stack.** Alike items in a container share a row. Under **How many**, type how many of them you want. Scrolls always get a row each, because the same name can hold different spells.
- **Learn about an item.** Point at it to see what `RECALL` says, or what a scroll holds. Right-click it for Recall, Inspect, Analyze and Read. If it has to be held for that, it's taken out and put back.
- **Sort** by clicking **Item** or **Category**. Click again to turn it around. The categories are the game's own, so what the game doesn't sort has none.
- **Ignore** a container you never want to see here. Press **Containers...** to bring it back.

Then pick what to do with the ticked items:

| Action | What happens |
| --- | --- |
| Drop | Drops them on the ground |
| Sell | Sells them to whoever buys in the room, such as the pawnbroker or the gem dealer. What they don't want is put back |
| Move to | Puts them in another of your containers |
| Discard in | Throws them in a bin, or puts them in another container in the room |
| Give to | Offers them to someone one by one. The next is offered once the last is accepted |

Good to know:

- You need a free hand. Items go through it one at a time.
- Before Drop, Sell and Discard, a warning lists the items. Nothing happens until you press **Accept**.
- Drop, Sell and Discard keep items you marked with `MARK`. If you use the game's `SaferDrop` flag, **Accept** answers its question too.
- If a buyer makes an offer below what an item is worth, a box shows it. **Sell** takes the offer. **Cancel** puts the item back and goes on with the next.
- If there's a bin in the shop, a box after the sale lists what the buyer didn't want. Tick what is junk and press **Bin it**.
- If a buyer pays with a note, it is stowed for you.
- Each item is unticked once it's done. What is still ticked wasn't handled.
- It stops at the first thing that goes wrong, such as a full container or a declined offer, and puts that item back.
- **Stop** finishes the item in hand first. It takes back an offer that is still open.
- It can't see into closed containers. Open them, then press **Refresh**.

## Your player shop

The **Shop** panel runs your shop without typing the `SHOP` commands.

### Set it up

1. Open **Shop** from the Panels list, under World.
2. Stand in your shop and press **Lock this room as my shop**. Nothing is ever sold, pulled or changed in any other room.
3. Press **Read the shop**.
4. More than one room? Press **Find my other rooms**. It walks to each one and learns the way. Do this again if you move a room.

### Use it

| Page | What you can do |
| --- | --- |
| Shop | See the silver, the total listed, the rent and your sign. Deposit, withdraw, and change the sign |
| Sell | Pick a container, tick what to sell, set the prices, and list it all at once, in any of your rooms. For a stack, choose how many |
| For sale | See what's in every room, change prices, and pull things back out |
| Partners | Add and remove people who can sell from your shop |

Prices can be short: `125,000`, `250k` or `1.5m`.

Point at an item to see what the game says about it. Right-click it for Recall, Inspect, Analyze and Read. If you're a bard, `RECALL` may also try to unlock the item's loresong.
