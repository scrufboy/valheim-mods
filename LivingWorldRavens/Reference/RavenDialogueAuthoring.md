# Raven dialogue authoring

The bank gives the live Ollama writer a compact example for the exact game cue. Each example is a complete exchange. Hugin sets up a question, warning, or observation. Munin answers that specific thought, sometimes by undercutting it. Keep the exchange short enough to follow a factual heading or fit the existing card.

## How a cue becomes dialogue

1. The server records an event such as `PlayerPortalTravel` with its existing route, character, time, and observed facts. The heading gives people the news.
2. `RavenBanterBank.json` maps that route to the evidence it supplies, the limits on what the birds can infer, and the current delivery mode. Use the exact route to distinguish a raid starting from a raid ending, or a first arrival from a returning character.
3. The writer gets one whole authored exchange, available event facts, relevant Valheim lore, and recent records for the same character or realm. A quiet check-in can use an equipment or kill-credit example when its journal supplies that recent activity. The game facts and the writing example have separate fields in the prompt.
4. The reply is reviewed for grounding, repetition, and the voices requested. The existing audit records the chosen example ID and the result. A draft that copies a bank line fails the repetition check. The regular report and authored fallback stay on the usual route.

## Writing and review

- Keep a stable ID per complete pair. Rotate pairs together so the answer stays attached to its setup.
- Start with a specific conversational move. A warning can be answered with practical advice, an optimistic guess with a dry correction, or a question with an honest uncertainty. Vary the move across each category.
- Write against the cue’s evidence. A held hammer invites a question about building. A kill-credit entry permits a credit callback, with shared participation possible. A mapped portal gives a label and possibly a pairing. The journal’s first biome record is a local milestone.
- Keep speech distinct from labels, structured facts, styles, and emoji selection. Model output can still specify styles and reactions. The Connector and renderer retain ownership of headings and artwork.
- Review groundedness, voice distinction, whether the second line actually answers the first, and whether the joke has appeared recently. Use the audit to find repeated rejections before changing prompts.

### How the two birds cover the same moment

| Voice | Leads with | Useful vocabulary and rhythm |
| --- | --- | --- |
| Hugin | The change, a rally point, or the question people on the ground can act on | Short clauses, concrete nouns, and verbs like watch, check, pick, or follow. Build excitement only when the cue earns it. |
| Munin | The reason the detail matters, a verified memory, or the measured reply | A dry observation, occasional warmth, and phrases like if it helps, when we know, or give it a moment. Let the evidence decide how certain he sounds. |

Read the two lines without the labels to see whether the voices are still distinguishable. Swap the order to check whether Munin was really answering. If the two lines still read as independent announcements, rewrite the reply so it picks up Hugin’s exact question, image, or assumption.

Give Hugin declarative calls as well as questions. Munin can answer with a question when it puts a useful choice back to the group. Favor exchanges where each line has a different job. An alarm might earn a short call and a tactical reminder, while a settled scene might earn a small observation and a genuine question back. Keep consecutive posts out of the same question-and-answer rhythm.

### Realm wording and evidence

| When known | Natural wording | Required evidence |
| --- | --- | --- |
| Location | “In Bonko,” “in the Meadows,” “by the gate” | Realm, biome, or position respectively. Leave the last two out when unavailable. |
| Availability | “Bonko is open,” “the gate’s open,” “room by the hearth” | A join-ready signal supports a public invite. The hearth can be a metaphor for welcome. |
| Viewpoint | “Over Bonko,” “from the watch,” “from up here” | These can describe the speaking bird’s perspective. A bird’s vantage point supplies no new player activity. |
| Time | “At the start of the watch,” “when you’re ready” | Use dawn, now, an hour, or tonight only with the appropriate game or real-world context. Keep public greetings time-neutral when reader time is unknown. |
| Participants | “You,” “they and their,” the exact character name | Use display names exactly, and take direct address from the event target. “You all” or “your party” requires a known group. |

Vary the construction by intent and context. A formal heading can say “In Bonko.” A bird replying to a newcomer can say “What are you hoping to find?” with no repeated realm name. Keep adjectives and adverbs accountable. “Another,” “already,” “again,” and “finally” can turn a neutral observation into an invented history or elapsed time. “Quiet” describes a watch with a known lack of events. It does not establish an empty realm unless the roster is empty.

For a Forsaken, keep discovery, active encounter, first realm defeat, and later confirmed slaying distinct. Boss art can label the phase. The caption still needs the game event to support it. Iron Gate uses the name Eikthyr in its progression notes, which also describe the use of his antler. Treat a possible reward as advice until a pickup is observed. [Iron Gate’s progression notes](https://www.valheimgame.com/support/getting-ready-for-the-ashlands/)

For approved language and corrections, save `raven-dialogue-feedback.json` in the realm's `lwc-ravens/reference` folder. The writer checks for edits at most every 30 seconds. An invalid edit leaves the last readable set in effect.

```json
{
  "version": 1,
  "entries": [
    {
      "id": "feedback-portal-first-review",
      "route": "PlayerPortalTravel",
      "decision": "rewrite",
      "exampleId": "portal-travel-01",
      "hugin": "How much of a walk did that save?",
      "munin": "Save the answer for somebody carrying the stone.",
      "guidance": "The recorded tag names the portal. A destination needs its observed endpoint."
    }
  ]
}
```

Use `keep` to add an approved pair, `rewrite` to substitute a pair and optionally add a brief correction, and `retire` with an `exampleId` to exclude a pair. A rewrite or retirement of an original example follows that example across routes that share its category. The audit contains the example ID when a pair was supplied. Use game or operator evidence to correct facts in the journal or reference guides. Use editorial feedback to improve how the birds speak about those facts.

The production DLL embeds the bank. The JSON beside the staged DLL is the readable authoring source. For immediate editorial changes on a deployed realm, use the feedback file. The renderer can use the staged `card-art/emotes` directory inside the realm's existing `lwc-ravens/card-art` directory. Hugin faces right and Munin faces left. Their reactions choose among available expressions, with the existing event portrait as a fallback.

Use `Replay-RavenEvents.ps1` to generate an offline gallery with sample reports, Discord payloads, and production card renders. The gallery gives writers a quick way to check that headings, expressions, and the two lines agree about the same event.

## Extending the repertoire

Add a category when a mod exposes a verifiable signal. Record the source, exact route, actor and target when known, the condition for mentioning it, and what the event actually proves. Individual achievements, exact food consumption, and who placed a building piece require a verified source before they can enter a player’s story. Meanwhile, the Valheim guides can inform advice about those activities.

Slack uses explicit triggers for automated messages. Its newer Slackbot retrieves relevant workspace material and keeps editable memories for preferences and topics. The equivalent here is selecting the game cue and its evidence before Ollama starts writing, then making the saved writing feedback reviewable. [Slack automated messages](https://slack.com/help/articles/48274850071187-Create-automated-messages-in-Slack) · [Slackbot memory](https://slack.com/help/articles/52916888307091-Build-your-Slackbot-memory) · [How Slack rebuilt Slackbot](https://slack.com/blog/productivity/how-we-rebuilt-slackbot)

Yarn Spinner's conditioned line groups and ink's shuffle patterns informed the complete-pair rotation. The current mod reads JSON through its existing C# path. [Yarn Spinner line groups](https://www.yarnspinner.dev/docs/yarn/02-fundamentals/12-line-groups/) · [ink authoring guide](https://www.inklestudios.com/2022/01/20/ink-official-guide)

The same reviewed cues can later supply training examples. Preference training requires a prompt and a human-approved and rejected answer for that prompt. Keep an independent set of gameplay scenarios for model comparison. [Hugging Face TRL preference data](https://huggingface.co/docs/trl/dpo_trainer)
