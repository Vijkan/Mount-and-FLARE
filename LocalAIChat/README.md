# Local AI Chat — Bannerlord mod (v1.1)

Talk freely with any lord, lady, companion or notable, answered by your own local LLM.
In any conversation pick **"I'd like to speak with you freely."**, type what you want to say,
and the character answers in character. Each character remembers your past talks (saved in
your save file).

## What characters know

Every time you speak, the character is given what they would know **right now**, read
from your loaded campaign. A lot of it is information the game never shows you directly.

**History from your save.** When a save loads, the mod reads the history Bannerlord keeps
inside it: declarations of war, peace treaties, battles, sieges, captured towns and castles,
deaths and executions, raided villages, clans changing sides, armies gathering, marriages,
kingdom decisions. It's topped up every in-game day. You'll see
`[Local AI Chat] Read N recent events from this save's history.` when a save loads.
The character hears two kinds of news:
- **Local talk:** anything that happened at nearby places or to their own family and clan.
- **News from across Calradia:** wars, peace, fallen kingdoms, captured towns, dead rulers.

**Where they are.** For the nearest settlements:
- who holds them, how prosperous they are, how long the food will last
- whether the people are restless or the streets lawless
- garrison and militia size
- sieges in progress, and villages being raided or recently burned
- which lords are staying there and who is locked in the dungeon
- the local notables and what is troubling them
- bandit hideouts nearby, including ones you haven't found yet

**On the roads.** Armies nearby and where they're heading, enemy warbands, bandit bands,
merchant caravans, and enemy armies further off.

**Themselves.** Their party, or the army they ride in. Their captivity, if they're a
prisoner. Their clan's fiefs and money, their family (living and dead), their closest
friends and worst rivals. And how they really feel about their own ruler: a lord who
resents their king may hint at it to someone they trust.

**Politics.** Their realm's ruler, strength and wars, including how long each war has
lasted. Their realm's armies and what the council is voting on. Plus a short overview of
every other kingdom.

**Trust matters.** A friend shares secrets. A stranger gets ordinary news. An enemy guards
troop numbers and plans, and may lie to you.

To see exactly what a character knew, open `Modules\LocalAIChat\last_prompt.txt` after
talking to them.

## 1. Start the AI server

Any OpenAI-compatible server works. With llama.cpp:

```
llama-server -m <model>.gguf -c 12288 -ngl 99 --host 127.0.0.1 --port 8080
```

The world knowledge makes each prompt roughly 2–4k tokens before chat history, so use a
context of at least **12288** (`-c 12288`).

**Your hardware:** the game uses the R9700, so put the model on the WX 9100 with
`--device Vulkan1`. Run `llama-server --list-devices` to check the number. The 35B-A3B at
Q3_K_M doesn't fully fit in 16 GB, so add `--n-cpu-moe 8` and raise it until the model loads.

## 2. Build and install

Needs the .NET SDK (6 or newer): https://dotnet.microsoft.com/download

```
cd LocalAIChat
dotnet build -c Release
```

If Bannerlord isn't in the default Steam folder:

```
dotnet build -c Release /p:GameFolder="D:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord"
```

The build copies everything into `<Bannerlord>\Modules\LocalAIChat\`. Enable **Local AI Chat**
in the launcher's Mods tab and load a campaign.

**Updating from v1.0:** the build doesn't overwrite an existing `config.json`. To get the new
settings, delete `Modules\LocalAIChat\config.json` before building, or copy the new keys in
by hand.

## 3. Settings — `Modules\LocalAIChat\config.json`

| Key | What it does |
|---|---|
| `Endpoint` | Chat completions URL of your server |
| `Model` | Model name (llama-server ignores it) |
| `Temperature` | Creativity; 0.6–1.0 is good for roleplay |
| `MaxTokens` | Max reply length |
| `HistoryTurns` | How many past exchanges each character remembers |
| `TimeoutSeconds` | How long to wait for a reply |
| `DisableThinking` | Turns off Qwen3 reasoning so replies are fast |
| `ExtraSystemPrompt` | Anything extra you want every character to follow |
| `LocalRadius` | Map distance that counts as "around here". Raise it if characters know too little about their surroundings, lower it if they know too much. |
| `MaxNearbySettlements` | How many nearby places they describe |
| `MaxLocalEvents` | Lines of local/family news |
| `MaxRealmEvents` | Lines of news from across Calradia |
| `EventMaxAgeDays` | Ignore history older than this (84 days = 1 Calradian year) |
| `DumpPromptToFile` | Write `last_prompt.txt` so you can see what they knew |

Restart the game after editing.

## Notes

- Everything is read live from the campaign, so it is always current and matches your save.
  Nothing extra is stored: the history comes from the game's own log, which is part of the save.
- The game trims very old log entries itself, so events from many years ago may be gone.
- Members that TaleWorlds renames between game versions are read defensively. After a game
  update, a missing detail just drops out of the prompt instead of crashing the game.
- If you remove the mod, your saves still load. The chat history is just ignored.
