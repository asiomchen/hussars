# Original Cossacks 3 skirmish: first minutes, observed (2026-12-14)

One 1v1 random-map game in the original (Steam build 2.2.3.92.6008, Russian locale, Windows), played to copy what our skirmish lacks.
Screenshots are local only (not committed, the game's art): `build/references/c3-skirmish-2026-12-14/NN-*.jpg`, numbers below.
Observed facts are marked [seen]; guesses [guess].

Lobby: me (England) vs one AI "Нормальный" (England); Summer, Land, relief random, starting resources "Тысячи" (Thousands, 5000), minerals "Много" (Rich), map size Normal. The settings dropdowns did not open for me, so these are the lobby's own defaults.

## Lobby and loading (01-03)

- [seen] 8 player slots; AI choices Пусто / Нормальный / Тяжелый / Очень тяжелый / Невозможный (matches docs/ai.md); a fresh lobby had three "Очень тяжелый" AIs, random nations, colours red, blue, teal, purple, team "-".
- [seen] Nation list order: Random, Austria, France, England, Spain, Russia, Ukraine, Poland, Sweden, Prussia, Venice, Turkey, Algeria, Netherlands, Denmark, Portugal, Piedmont, Saxony, Bavaria, Hungary, Switzerland, Scotland.
- [seen] Loading screen: full-width painting, a parchment scroll under it with the stage text ("Загрузка окружения...").
- Copy: our lobby lists 4 AI levels the same way (done); nation order; loading screen with stage text on a scroll (ours has a status line).

## Start (04-06)

- [seen] 18 peasants in a 6x3 block, no buildings. All six resources 5000; food falls at once (4993 at 0:05: upkeep with no farms).
- [seen] Top left: house icon with "18 из 0" in red (population of capacity, red when over), below it an idle-peasant button with the idle count, then a third button.
- [seen] Top right: "Меню игры" button and a small side tab. Bottom right: score list per player in player colour ("AntonSiomchen : 3.60", "Нормальный : 3.60") and "Длительность 0:5" (game time), above the minimap.
- [seen] Minimap: black where unexplored, a lit patch where explored, white trapezoid camera frustum, 2 px red (player colour) border.
- [seen] Fog: plain black with a soft ragged edge (not the remake's white cloud). Ground that leaves sight goes back to black (bottom-right corner re-darkened by 2:03).
- [seen] Round coloured markers float over mine deposits (red = iron, grey = coal, gold = gold), visible from the start.
- [seen] Selection: yellow ground ring per unit. Some unselected own units show a blue ring [guess: units given an order this moment, or the previous selection].
- [seen] Peasant panel: title "Крестьянин - Англия", portrait with count, hp 50 with green bar, attack 20, shield; build grid 6x3. At start only Mill, Mine and Town Centre are lit; the rest dimmed.
- Copy: the "N из M" population counter turning red; idle-peasant button with count; score list and game clock; mine markers; yellow selection rings (ours are white: check refunit.prop colour again).

## Town centre (07-10)

- [seen] Placement ghost: the building translucent green-grey over an opaque paved footprint with a light edge (mill and smithy: bare-earth disc). Valid spot = grey-green.
- [seen] Placing takes the full price at once (700 wood, 700 stone for the centre).
- [seen] All 18 peasants walk to the near side, then spread round the outline; scaffolded walls show within 3 s.
- [seen] Built at 0:56 (placed ~0:30, so ~25 s with 18 builders). Event line bottom-left: "Построено здание: Городской центр". Population becomes "18 из 100" (the centre gives 100 places). Score +10 per centre (3.60 → 13.60); the AI had its centre about 10 s earlier.
- [seen] After the centre: House, Mill, Storehouse, Mine, Church, Port lit; Smithy lit; Barracks still dim.

## Centre panel and training (12-16)

- [seen] The panel shrinks to the centre's content: title, portrait with hp 4030, a 3x4 grid with the peasant, the idle-peasant button (count, tooltip "Выбрать всех свободных крестьян (Ctrl+P)") and a "XVIII" century upgrade slot.
- [seen] Tooltip: dark panel, title "Крестьянин", "Еда: 100  Время: 12.5" with numbers in gold, then "—" description lines. Matches our sim (100 food, 12.5 s).
- [seen] Shift-click queues 5; two Shift-clicks showed a "10" badge and a green progress bar under the icon; 1000 food taken at once.
- [seen] New peasants appear at the centre's corner and stand there (no rally point set).
- Open: gold fell 5000 → 4785 around the same moment, cause unknown (not the peasant price).

## Mill and fields (11, 17, 18, 20, 25, 26)

- [seen] Mill: 30 wood, 150 stone; built in ~30 s by 7 peasants; "Построено здание: Мельница". Its construction shows scaffolding, a cart and a stack of stone blocks.
- [seen] When the mill finishes, a large square ring of wheat fields appears round it on its own (about 3x the mill's size each side, the mill in a clear square in the middle).
- [seen] Fields ripen: green at 1:48, yellow by 2:35, gold by 3:14.
- [seen] Right-click on the field with 17 idle peasants: they spread over the field and harvest bent over; food income "(17)" shows within seconds; food 3510 → 4913 in ~40 s.
- Copy: the field ring round the mill and its colour stages; spreading harvesters.

## Storehouse and smithy (19, 20, 27)

- [seen] Storehouse ("Склад") 50 wood; built by 3:03. It lit Market, Wall, Gate and Tower; Barracks still dim.
- [seen] Smithy tooltip "Кузница (L)": wood 100, stone 30, iron 640, time 114; (L) is the hotkey.

- [seen] Smithy built at 5:23 ("Построено здание: Кузница") with 9 peasants; its construction stage shows scaffolds and ladders round low walls (28). The Smithy unlocks Barracks and Stable (29).
- [seen] Placing on fields is invalid: the whole ghost (model and footprint) turns red-orange (30). Valid spots stay grey-green.

## Fields over time (28, 31)

- [seen] Harvesting leaves dark green bare strips where peasants worked (5:10); by 7:08 those patches regrow light green, then ripen again. Food 3510 at 4:00 → ~9900 at 7:20 with ~17 peasants on one mill's fields.

## Score

- [seen] At 7:22 the scores were 21.3 (me: centre, mill, storehouse, smithy) vs 66.3 (Normal AI), so the AI on "Нормальный" still out-builds a slow human early.

## Barracks and first army (user-play/user-01..09, played by the user)

Frames are full-screen captures every 20 s, 7:54 to 10:35.

- [seen] A Barracks ("Казарма 17в.") foundation starts at 10 hp and shows grey walls under scaffolds (01). It was done by 8:14 (02): about 50 s after placement, with about 10 builders.
- [seen] Finishing the Barracks raised the population cap from 100 to 250 ("28 из 100" → "28 из 250", 01 → 02).
- [seen] The finished Barracks has 40000 hp (the Mill has 20000). Its panel (04, 08) shows unit icons in the top row (pikeman, musketeer; the others dimmed), with a green queue count on the icon (21 at 8:54, 10 at 10:15). Below are two upgrade columns with sword-II and shield-II icons (attack and defence).
- [guess] 11 pikemen came out between 8:54 and 10:15, about 7 s each. Only the population count confirms this, and it includes peasants.
- [seen] New units walk to a rally point drawn as a red X on the ground (04, 08). They gather as a loose clump with blue selection rings, not a drilled formation (06-08).
- [seen] Mill upgrade done at 8:34: "Усовершенствовать способы переработки зерна (сбор еды +140%)" (03). Over the next 2 minutes food rose about 4 times faster (10.2k at 8:34 → 17.3k at 10:15, with 16-17 peasants).
- [seen] A second Storehouse was built next to the town centre at 9:34-9:54 and cost about 75 wood and 30 stone (06-07; the first cost 50 wood).
- [seen] Fog: ground that the pikemen walked past turns black again behind them (08).
- [seen] The "В главное меню" confirmation is a smaller parchment over the menu: "Текущая игра будет потеряна! …" with Да / Нет. The world behind it is dimmed (09).
- [seen] Score at 10:15: 28.5 for the player vs 75.4 for the AI. Gold stays near 3.9k and iron near 3.7k because nothing mines them.

## Resource bar (21)

- [seen] Wood, Food, Stone, Gold, Iron, Coal, each an icon and "value (N)" in grey, where N is the number of peasants gathering that resource (food (17) with 17 on the fields; wood (5) once 5 were sent to the trees at 10:15).

## In-game menu (24)

- [seen] Parchment panel: Продолжить, Передать ресурсы, Настройки, Сохранить повтор, Сохранить игру, Загрузить игру, Сдаться, В главное меню. The world stays undimmed; the score list hides while it is open.
- Copy: "Transfer resources" and "Save replay" are missing in ours.

## Could not test

- Wood: right-click on several trees gave no order (peasants walked once to the forest edge and went idle). [guess: the click missed a choppable trunk.]
- Synthetic mouse and keyboard input reached the game only for a second or two after a real click or a minimize/restore of its window, then the game ignored it (keys too). The user played 7:54-10:35 by hand (frames in `user-play/`, one every 20 s). Formations (officer, drummer), combat and the AI base were still not reached.
