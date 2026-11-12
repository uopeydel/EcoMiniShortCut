# How EcoMiniShortCut works without d3d8.dll (2026-10-25)

eco.exe neko935 (1.239.0.1, 32 bit, ASLR on). Addresses are Ghidra addresses (image base 0x400000); the program adds the real
image base. Sources: EcoTools `work/output/exeindex/decomp` (Ghidra decompile of every function), EcoTools docs/exe/SKILL_COMMAND.md,
GROUND_SKILL.md, SKILL_USE.md, then checked live on 3 running games (Carldy, HelperI, HelperX).

## สรุปภาษาไทย

- **อ่าน**: ทุกอย่างอ่านจากหน่วยความจำของเกม (ชื่อ, สกิลที่เรียน + เลเวล, ผู้เล่น / พาร์ทเนอร์รอบตัว + ช่องยืน, สถานะกำลังร่าย) ไม่ใช้ log แพ็กเก็ต
- **สั่ง**: วางโค้ด x86 เล็ก ๆ (บล็อก 4 KB) เป็น window procedure ของหน้าต่างเกม แล้วส่งข้อความ 0xBE51 หาหน้าต่าง:
  เกมรันโค้ดนั้นใน thread ของเกมเอง (ระหว่างเฟรม เหมือน Present ของ d3d8.dll) และเรียกฟังก์ชันกดสกิลของ client ชุดเดียวกับ d3d8.dll
- client ตรวจระยะ / MP / คูลดาวน์ / มองเห็น และสร้าง packet เอง (token สุ่มของ 0x1387 ด้วย): ไม่ได้ส่ง packet ปลอม
- ก่อนติดตั้งตรวจ byte ต้นฟังก์ชันทั้ง 4 ตัว (เหมือน d3d8.dll): eco.exe คนละรุ่น = ไม่ทำอะไร

## Data read from memory

| what | where | from |
|---|---|---|
| world object | `*(u32*)0x095A9C64` | `mov ecx, [0x095A9C64]` before FUN_008E6360 / FUN_008E4530 callers (e.g. FUN_00915610) |
| own actor id | world +0x34CC0 | FUN_008E6370 |
| own actor (player object) | world +0x34CC4 | FUN_008E6360 |
| actor lists | world +0x14 players (own + others), +0x1C monsters, +0x24 NPCs, +0x2C partners / pets, ... +0x64 | FUN_008E4530 searches 11 MSVC `std::map<int, actor*>` (head ptr, size; node [0] left, [1] parent, [2] right, +0xD isnil, [4] key, [5] value; FUN_008CFDD0) |
| actor valid | actor +0x122C8 byte == 1 | FUN_008E4530 |
| position | actor +0x11824 float x, +0x1182C float z (1/100 cell from the map centre) | FUN_009309A0 |
| cell | `(int)((W*100*0.5 + (int)(x*100)*0.01)*0.01)`, `(int)((H*100*0.5 - (int)(z*100)*0.01)*0.01)`, W / H = u16 at grid 0x095AE7AC +0x28 / +0x2A | FUN_0053BBF0 |
| name | actor +0x118D4 MSVC `std::wstring` (24 bytes: text inline when capacity u32 +0x14 is 7, else a pointer in the first 4 bytes; length u32 +0x10). Players and partners; monsters keep something else there | live scan: HelperI / Carldy inline; 2026-10-26 "Astisalia" (9) = pointer, a 5-letter name with capacity 15 = pointer too (read inline it showed garbage) |
| cast bar | own actor +0x124E8 u32 cast time ms, +0x124EC elapsed (reset to 0 then grows each frame up to the cast time) | FUN_009011A0 (called by FUN_008BF1A0 only when 0x1389 says OK), FUN_00905AB0, FUN_008FD6A0 |
| skills | own actor: ids u16[100] at +0x12714 + group*200, level byte[100] at +0x12E1C + group*100, 9 groups (level 0 = not learned; +0x13524 = job level needed) | FUN_0053D510 (0x0226 handler) |
| skill state | own actor +0x123E4 u32: 0 idle, 1 aiming, 2 sent, 3 casting, 4 queued, 5 skill effect playing (seen live) | FUN_008BF1A0, FUN_009200F0 |
| aim mode | 0x0960334C (0 none) | GROUND_SKILL.md |
| walk then cast | 0x09603348 (0 none) | GROUND_SKILL.md |

Busy = skill state != 0 or aim != 0 or walk-cast != 0. Seen live: idle 0; 300 ms after a self skill 5; after a picked / ground skill 3; back to 0 when done.

## Did the cast work? (queue, 2026-10-26)

After the call, the program reads skill state, aim, walk-cast and the cast bar every 20 ms (`CastJudge`):

| seen | meaning | code |
|---|---|---|
| state 5 | success (skill motion / effect) | hit frame, HIT_EFFECTS.md |
| state 3 / 4 and the cast bar changed (cast ms differs from before, or elapsed moved) | success (server said OK, casting) | FUN_008BF1A0 -> FUN_009011A0 |
| everything idle again without the above | failed: the server refused (cooldown, MP, ...: FUN_00868600 sets the state back to 0 unless it is 5) or the client never pressed (FUN_009200F0 / FUN_00915090 return early: sitting, riding, events ...; state stays 0) | |
| still busy after 3 s, no sign | taken as success (for example walking into range), so the skill is not cast twice | |

Seen live: refused press on Astisalia (sitting in town 10065000): state stays 0, judged Failed at 0 ms. Success samples from 2026-10-25:
Cardinal state 5 at 300 ms, Holy Weapon / Gospel state 3 at 300 ms. The cast-bar sign itself has not been watched live yet.

Queue per game (`ClientQueue`, one thread per eco.exe): due rows of that character in order of the queue key (due time; on a tie the row
above goes first). It waits while busy, casts, judges the result, and on success waits until idle again. Next due = time of the cast +
seconds. On failure the row goes to the back of the queue (key = now) and waits 2, 4, 8 ... s (at most the row's seconds) before the retry.

## Skill table (data/effect/effect.ssp in the game folder)

Record 728 bytes per skill level: u16 id, name UTF-16 at 4-131, **byte 0x284 active (0 = passive: the skill info window FUN_007DDC60
writes GAME_SKILL_INFO_PASSIVE)**, level 0x286, MP 0x288, SP 0x28A, range 0x28E, target kind 0x28F (1 self, 2 actor, 3 actor / self,
4 ground), use flags u16 0x29A (0x40 support, 0x10 attack).
Buff = active, not attack, and (kind 1, or support). Attack / curse (2026-10-26) = active and attack flag 0x10: curses (Curse 3084,
Magic Sleep 6678, Mystic Slow 3140 ...) have flags 0x32 like attack skills. Target = a monster (world +0x1C map, actor valid,
position as players) within the skill range 0x28E (2026-10-28: no 5-cell cap; the client checks range as a square like ours, so in
range = no walk); ground = that monster's cell; kind 1 = cast at once. Several games spread their targets (`TargetClaims`, shared by
all queues): pick the monster the fewest other games aimed at in the last 30 s, on a tie keep this game's last one, else random.
`--dump` 2026-10-26: 5 games on map 20104000 saw the same monster ids at the same cells. The Nekogame client's effect.ssp already has English names.

## Calling the client (no d3d8.dll)

Block in eco.exe (VirtualAllocEx, RWX, 4 KB):

| offset | what |
|---|---|
| 0x000 | new window procedure: `msg == 0xBE51` -> `call block+0x100`, return eax; else `CallWindowProc(orig, ...)` |
| 0x080 | install thread: `orig = GetWindowLong(hwnd, GWL_WNDPROC)`, `SetWindowLong(hwnd, GWL_WNDPROC, block)` |
| 0x0C0 | query thread: current window procedure (exit code) |
| 0x100 | command, rewritten each time: `FUN_009200F0(skill, level)`; then `FUN_0091A390(actor)` or `FUN_0091A0B0(x, y)`; if aim mode is still set after the pick (client refused: range / sight / path), store it at 0x204 and call `FUN_00915440()` (cancel aim, like d3d8.dll) |
| 0x200 | original window procedure |
| 0x204 | aim mode after the pick |
| 0xF00 | "EMSC", version 1, hwnd, block: a restarted EcoMiniShortCut finds and reuses its block instead of adding another |

- user32 addresses inside the 32-bit game come from its own module list + the PE export table read from game memory (this program is 64 bit).
- The A or W user32 functions are chosen by IsWindowUnicode.
- `SendMessageTimeout(hwnd, 0xBE51, 0, 0, SMTO_ABORTIFHUNG | SMTO_BLOCK, 3000)`: the game thread runs the command between frames while it
  pumps messages. The block is left in place when this program closes. It only forwards messages then.
- Byte checks before installing: `55 8B EC 81 EC DC 02 00 00 A1 [cookie 0x00CFE83C]` (0x9200F0), `... 00 03 00 00 A1 [cookie]` (0x91A390),
  `... F8 02 00 00 A1 [cookie]` (0x91A0B0), `8B 0D [0x095A9C64] E8 15 0F FD FF 85 C0` (0x915440), each with the rebased address.

## Live checks 2026-10-25

- `--dump` on 3 games: names, maps and cells sensible (Carldy 20104000 17x25 cell 9,12; HelperX partner Tiny9 at distance 5); Carldy buff list
  = 16 active buffs (passives 101 / 104 / 803 removed by byte 0x284).
- `--cast` on Carldy: 3368 Cardinal (self) ok, state 5; 3075 Holy Weapon on own actor ok, state 3, aim 0; 3434 Gospel on own cell 9,12 ok, state 3;
  state 0 again a few seconds later; all games kept responding.
- GUI: two rows for Carldy due in the same second: row 1 "ใช้แล้ว 14:53:36", row 2 "ข้าม: กำลังร่าย / เล็งอยู่ 14:53:36".
- Test `HookLiveTests`: install / run / reuse / pass-through on the 32-bit `C:\Windows\SysWOW64\charmap.exe`.

## Walking, F1-F8 and player clicks (2026-10-28, not tried live yet)

- Walk: `FUN_0091F230(x, y, 0, 1, 0)` (cdecl, 5 args, walks a straight line; bytes `55 8B EC 83 EC 74 A1 [cookie]`, same as d3d8.dll `walk`).
  The client does not route around walls, so `Walker` plans with A* on the grid at 0x095AE7AC (EcoTools docs/exe/WALK.md, the same
  reading as EcoCrawler `ClientGrid.FromMemory`): walkable = record +0x0D & 2, +0x20 == 1, mask bit 0 clear. Legs are straight Bresenham
  lines (FUN_008F5610 rule) of at most 10 cells; at 7/10 of a leg the next leg is ordered from where the character is (no stop between legs).
- Warps: record u32 +0 & 0xFFFFFF = the .map event number (bytes 1-3; warps are 10,000,000 + n, also doors / triggers,
  EcoTools docs/formats/map_collision.md). Every event cell and the ring of 1 cell around it is closed for planning.
- Stale grid guard: the grid of the old map can stay in memory (EcoCrawler live 2026-10-25); no walkable cell within 2 of us = no walk.
- Map change while a walk row is on = all rows of that character are switched off.
- Player clicks: the window procedure (stub version 2) counts WM_LBUTTONDOWN at block +0x208. It cannot tell a ground click from a UI
  click, so `Walker.ClickKind` (user 2026-10-28: only walk clicks count) watches the next 600 ms: the character moves 0.3 cell while we
  gave no walk, or moves more than 30° off the direction of our leg = a walk click; no move / moving along our leg = a UI click, ignored.
  No new leg is ordered while deciding. A walk click = the player is in control until 1 s without clicks and 1 s without moving
  (own position +0x11824 unchanged). A version 1 block from an older run is chained, not reused.
- F1-F8: `WM_KEYDOWN` / `WM_KEYUP` (VK_F1 + n, scan code 0x3B + n) posted to the game window. eco.exe imports no DirectInput
  (only `GetKeyState`), so window messages should reach its key handler; whether the shortcut bar reacts to a posted key is not checked live.
- `--grid "name"`: read-only print of the grid, event count and the path to the 5 nearest monsters.

## Open

- Other players' names at +0x118D4 are assumed from the same class as the own actor (players map +0x14); no other player was near in the check.
- Casting on another player was not tried live (only on self / own cell); the client function is the same one d3d8.dll uses.
