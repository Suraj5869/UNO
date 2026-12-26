# UNO Flip Rules Specification

Version: 1.0  
Status: Accepted for implementation  
Primary rules reference: Mattel UNO Flip GDR44 instruction sheet  
Product decisions: 500-point match; challenges disabled; custom draw-pile recycling safeguard.

This document is the source of truth for the UNO Flip backend, frontend, bots, checkpoints, and automated tests. If implementation details conflict with this document, update the document through an explicit product decision before changing behavior.

## 1. Match configuration

- Players: 2–10 total participants, humans and bots combined.
- Each player starts with 7 cards.
- Every physical card has a Light Side face and a Dark Side face.
- A match consists of rounds. Round points accumulate.
- The first player to reach or exceed 500 points wins the match.
- Every round starts on the Light Side unless the opening discard is a Light Side Flip card.
- Challenge actions are disabled by product decision. This is a custom variation from the printed rules.

## 2. Physical deck and face composition

The deck contains exactly 112 physical cards. Every physical card has exactly one face for each side. Each side therefore has 112 faces; the sides are not separate decks.

### Light Side (112 faces)

Colors: Blue, Green, Red, Yellow.

| Face | Count |
|---|---:|
| Number 1–9: two of each number per color (18 per color) | 72 |
| Draw One: two per color | 8 |
| Reverse: two per color | 8 |
| Skip: two per color | 8 |
| Flip: two per color | 8 |
| Wild | 4 |
| Wild Draw Two | 4 |
| **Total** | **112** |

### Dark Side (112 faces)

Colors: Pink, Teal, Orange, Purple.

| Face | Count |
|---|---:|
| Number 1–9: two of each number per color (18 per color) | 72 |
| Draw Five: two per color | 8 |
| Reverse: two per color | 8 |
| Skip Everyone: two per color | 8 |
| Flip: two per color | 8 |
| Wild | 4 |
| Wild Draw Color | 4 |
| **Total** | **112** |

There are no zero cards in this UNO Flip deck. The Light and Dark face sets are paired into 112 physical cards. Wild faces are paired with non-Wild opposite faces so a discard pile flip cannot expose a Wild that would require a new color choice without a player action. A physical card keeps the same identity when its active face changes.

## 3. Setup

1. Determine the dealer by having each player reveal a card's Light Side; the highest number is the dealer. Symbol/action cards count as zero. Resolve ties randomly.
2. Shuffle the 112 physical cards.
3. Deal 7 physical cards to each player.
4. Keep the Light Side facing each player.
5. Put the remaining cards into the draw pile with Light Side down.
6. Reveal the top physical card to begin the discard pile with Light Side up.
7. The player to the dealer's left starts, and play proceeds clockwise.

Opening discard behavior:

- Draw One: the first player draws one card and loses their turn.
- Reverse: the dealer starts and direction reverses.
- Skip: the first player is skipped.
- Wild: the first player chooses the starting color.
- Wild Draw Two: return it to the deck, reshuffle as needed, and reveal another opening card.
- Flip: flip the discard pile, draw pile and all hands to the Dark Side; the player to the dealer's left starts using Dark Side rules.
- Dark Side opening cards cannot be the initial opening card because the round begins with Light Side up; they can become relevant after an opening Flip.

## 4. Turn and matching rules

On a normal turn, a player may play one card whose active face matches the top discard face by:

- Color;
- Number; or
- Action symbol/type.

A Wild card may be played on any card, even when the player has another playable card.

If a player cannot or chooses not to play a card, they draw one card. If that drawn card is playable, they may play it immediately. If they do not play it, or it is not playable, their turn ends. A player who voluntarily draws may not then play a different card from their hand during that turn.

A chosen Wild color becomes the active color for matching until another card changes it.

## 5. Light Side action cards

- **Draw One (+1):** The next player draws one card and loses their turn. Play on the same color or another Draw One.
- **Reverse:** Reverse the direction of play. Play on the same color or another Reverse.
- **Skip:** The next player loses their turn. Play on the same color or another Skip.
- **Wild:** The player chooses the color that continues play. It can be played regardless of whether another legal card is available.
- **Wild Draw Two (+2):** The player chooses the next color; the next player draws two cards and loses their turn. It may only be played when the player has no card matching the current discard color. Having a matching number or action symbol is allowed. Challenges are disabled.
- **Flip:** Play on the same color or another Flip. It changes the active side to Dark. It does not choose a color.

## 6. Dark Side action cards

- **Draw Five (+5):** The next player draws five cards and loses their turn. Play on the same color or another Draw Five.
- **Reverse:** Reverse the direction of play. Play on the same color or another Reverse.
- **Skip Everyone:** All other players lose their turns; play returns to the player who played this card. Play on the same color or another Skip Everyone.
- **Wild:** The player chooses the color that continues play. It can be played regardless of whether another legal card is available.
- **Wild Draw Color:** The player chooses a color. The next player draws until they obtain a card of that color, then loses their turn. It may only be played when the player has no card matching the current discard color. Having a matching number or action symbol is allowed. Challenges are disabled.
- **Flip:** Play on the same color or another Flip. It changes the active side to Light. It does not choose a color.

## 7. Flip transition

When a player legally plays a Flip card:

1. Put the played Flip card on top of the discard pile.
2. Turn over the entire discard pile. The played Flip card consequently moves to the bottom, and the previous top discard becomes the newly visible top card on its opposite face.
3. Turn over the draw pile.
4. Turn over every player's hand.
5. Change the active side from Light to Dark or Dark to Light.
6. Matching, colors, symbols and action effects use the newly active faces.
7. The active color is derived from the newly visible top discard face. A Flip card itself does not select a color.

Do not create, destroy, or replace physical cards during a transition. Preserve each card's stable identity and ownership.

## 8. Penalties, stacking and challenges

- Draw penalties are not stackable.
- A player receiving a Draw One, Draw Five, Wild Draw Two or Wild Draw Color penalty resolves it and loses their turn as specified.
- Wild Draw Two and Wild Draw Color retain their legal-play restrictions.
- Challenge actions are not offered or accepted. No challenge-related additional penalty is applied.
- A player cannot play multiple cards in one turn.

## 9. Draw-pile exhaustion and recycling

The platform uses this explicit custom safeguard:

1. Keep the top discard card in place.
2. Keep the bottom discard card in place when at least three discard cards are available.
3. Shuffle the cards between the top and bottom into a new draw pile.
4. Preserve the active side and active color; recycling must never trigger a Flip.
5. If fewer than three discard cards are available, preserve the top card and recycle any other available discard card so the game does not deadlock.

This top-and-bottom preservation is a platform-specific rule, not a rule stated in Mattel's printed instruction sheet. The bottom card may be a Flip card, so it must remain the same physical card and must not be mistaken for the active top discard.

If no card can be recycled, the engine must handle the exhausted-pile state deterministically rather than loop forever.

## 10. UNO declaration

When a player plays their next-to-last card, they must declare UNO. If they fail to do so and another player catches them before the next player begins their turn, they draw two cards. If they are not caught in time, there is no penalty.

The server owns the declaration window and validates the penalty.

## 11. Round completion and scoring

A round ends when a player has no cards remaining. If the final card is Draw One, Draw Five, Wild Draw Two or Wild Draw Color, the next player resolves the applicable penalty before scoring.

Score points for the cards remaining in opponents' hands using the face on the side active when the round ended:

| Card face | Points |
|---|---:|
| Number 1–9 | Face value |
| Draw One | 20 |
| Draw Five | 20 |
| Reverse | 20 |
| Skip | 20 |
| Skip Everyone | 20 |
| Flip | 20 |
| Wild | 50 |
| Wild Draw Two | 50 |
| Wild Draw Color | 60 |

The round winner receives the total points from opponents' remaining cards. If no player has reached 500, shuffle and deal a new round. The first player to reach or exceed 500 points wins.

## 12. Information visibility and multiplayer security

- The server is authoritative for card ownership, active side, legal actions, penalties, turn progression and scoring.
- A player receives the faces of cards in their own hand for the active side.
- Other players receive only opponent card counts and public information. Never send opponent card identities or either hidden face.
- Never send draw-pile order or card identities to clients.
- The client may render a side-specific card-back design for opponents, but the back is presentation only and contains no hidden card data.
- Humans and bots use the same server-side action validation path.

## 13. Implementation invariants and acceptance criteria

- Exactly 112 unique physical card IDs exist in a newly created deck.
- Each physical card has exactly one valid Light face and one valid Dark face.
- Each side independently matches the face composition in Section 2.
- Number faces are 1–9; there are no zero faces.
- Every Flip transition changes only the active face/side, not card identity or ownership.
- Classic UNO card models and behavior remain unchanged.
- Tests cover deck counts, face validation, physical identity, seeded face pairing and shuffle card conservation.
- Any future rule change must update this document and its tests in the same change.

## Reference

Mattel, UNO Flip GDR44 instruction sheet:  
https://service.mattel.com/instruction-sheets/files/GDR44%20UNO%20Flip%5BEnglish_French_German_Spanish_Portuguese%5D%5B5LG%5D.pdf
