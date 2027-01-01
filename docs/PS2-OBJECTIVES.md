# Original PS2 objectives

Recovered PS2 maps opt into their original objective rules with `bPS2Objective` on their objective actors. Existing maps retain their current rules. Map codes end in `P` to distinguish the original layouts from PC remakes.

The map's own class defaults and actor properties bind the recovered assets. The published shared classes and audio packs do not change. Both peers need the runtime that registers `Ps2Modem` and `Ps2ModemEffect`.

## Vials and consoles

`SFlag` retains its original green vial mesh. Its authored computer reference selects the animated console; the vial sits 25 units above it and the pickup interaction sits at the source forward offset. Carrying uses the source **right thigh**, `B R Thigh`, with relative location `(-10,0,10)` and rotation `(16000,0,0)`. The original PS2 bone pose uniquely matches that named bone in the retained meshes and the runtime body. Alarm locking lowers the vial, and unlocking raises it at the source speed. Extraction delivery uses the PS2 drop volume's touch behavior.

The source mesh is also an explicit `Ps2SourceStaticMesh` property. It travels in the initial PS2 network profile and binds both the live and reset meshes, because a replacement actor starts from the PC factory before its authored properties arrive. A return, reset or late spawn must not restore the PC ARGUS rack. Tube messages use the original PS2 English wording for this profile.

The original modes have different objectives. Neutralization hacks the case in place and completes without carrying a tube. Extraction takes, carries and delivers the tube. The Station source missions and English mode descriptions distinguish these flows; the extraction pickup actions are the ordinary low/forward pickup clips, not an additional timed case hack.

The actual Use flow follows the [original PS2 pickup states](../spec/objectives/ps2-pickup.md), including the 80-unit stand position, crouched height adjustment and original repositioning choice. The fixed pickup cylinder and authored objective labels survive remote actor creation.

The twelve versus layouts appear in the regular Create Session picker even while Story is selected; choosing a map selects a supported mode. Spy Training P and Mercenary Training P appear in their side's training browser and launch with that side. They are single-team layouts, so they are not offered as versus matches. The training launch and movement do not establish parity with all original tutorial scripting or progress tracking.

`SComputerObjectiveTrigger` uses the original four ND133 animation clips, five state materials, and nine-way animation dispatcher. The original material graph includes the liquid texture panner and its separate emissive mask. Replicated state drives the client view; gameplay timers run on the server independently of rendering.

The runtime network layout carries an explicit animation command and serial. It handles a paused neutralization capture, a reversal or replay with the same visual state, and a joining client's current source frame. Neutralization restores its saved progress only after the original reverse-alarm and accelerated hack timeline; a renderer callback cannot complete that gameplay delay.

The retained `nd133_1mesh` asset contains the original PS2-authored skeleton and animation tracks. The recovery verifies the bind skeleton and animation arrays against the disc. The cooked PS2 GPU mesh does not retain the same editable point representation, so rendered vertex equality for this retained skeletal mesh is not asserted.

## Sabotage modem

On PS2 maps, the spy selects the Modem gadget and places it against nearby world geometry inside an active bomb target. Placement checks the source range, target cylinder, lock state, console visibility, refire delay, and existing modem. One charge is available; refilling restores that charge. A spy whose modem is used up takes another at any ammo crate, also at one that otherwise serves mercenaries only (OpenSCCT). The HUD says so near an active target. On a map without an ammo crate the spy who placed a modem gets it back when it is destroyed.

The modem has no slot key. It is reached by cycling (5 and 6 or the mouse wheel by default). OpenSCCT adds two things for a living spy near an active target that has no modem yet:

- **A line on the HUD.** It names the key or controller button that selects the modem. Once the modem is selected, it names the button that places it. When there is no usable wall in front, it says to face a wall close to the target.
- **The Use key selects the modem.** Every other use of the key comes first: a grab, a pipe, a hack, the interaction menu, a wake-up or an elbow. The selection goes to the server like any other (`ServerSelectedGadget`). Placement stays on the gadget button.

Only Sabotage and Story give a spy the modem (`Loadouts.IsBombMode`). Neutralization and Extraction do not. The PS2 ports often come as one map for each mode: Mount Hospital is `MHO05P` for Neutralization, `MHO05EP` for Extraction and `MHO05SP` for Sabotage.

The placed modem uses the recovered PS2 mesh, has one hit point, and starts the target's capture timer. Mercenaries can shoot it or remove it. Interrupted capture retains elapsed whole seconds. Destruction uses the recovered three-emitter smoke/flash preset and map-local textures.

The active beep uses the retail `Armes_impacts.Armes.ProxMine_ACTI_1` asset, identified through the same source mine class/default reference. This is a documented compatibility audio alias; exact PS2 PCM identity is not asserted for that beep.

The hidden placement target remains relevant to clients and replicates its source cylinder separately from collision, so local gadget validation uses the same bounds as the authority. The gadget carries the map profile with its initial inventory properties, even if its target channels arrive later. Placing uses the modem's surface check instead of the PC weapon's muzzle-clearance check.

## Bots

Bots play these objectives by the same rules as people.

- **Planting** (`SpyAi.Ps2.cs`, `AiWorld.Ps2.cs`). The floors round each target are tried with the game's own placement checks until up to twelve places to stand are known. The spy goes to the cheapest one, stands up, selects the modem, looks at the wall and presses alternate fire. He leaves a target alone while a modem runs on it. With his one modem used up he fetches another at an ammo crate.
- **Answering a modem** (`MercAi.Bombs.cs`). Mercenaries treat it as any planted bomb, at the place of the modem itself. They shoot it from the first place with a line of fire or take it off the wall. They do not charge at it, because it does not stop them.
- **Delivering.** The carrier walks into the drop volume. A vial that lies about is taken up by walking over it.
- **A stolen vial** (`MercAi.Vial.cs`). The mercenary nearest to the drop zone holds it. The others go to the first place on the likely way from the console to the zone that they can reach before the carrier, come back along that way and search at its start. They know the theft, the place it was taken from and where they or a mate last saw the carrier. Where he is now they do not know. The nearest one sends a dropped vial home.
- **Neutralization** is a hack like any other. A console that only shows the state of a vial or a target is never hacked or guarded for itself.

## Verification

Objective tests cover the opt-in rules and existing PC behavior. Integration tests use the actual host/client actor factory, replication, and destruction paths. The `ps2-objectives` game smoke loads `DTK02P`, checks the recovered console clips and liquid shader, changes the server's alarm state, and renders the replicated modem and destruction effect. It saves screenshots when `SVM_PLAY_SHOTS` is set.

The carry inspection moves only the test pawns to an existing mercenary start and uses actor fill lighting to make body intersections readable; source geometry and attachment transforms stay unchanged. `SVM_PS2_STATION_NEUTRALIZATION=1` selects a fresh `GAR09P` normal-map-rules check through actual Use, the complete capture timer, and completion with no carried tube on either peer.

Network tests run profiles 100 and 300. They prepare a client map by deleting its replaceable objectives, respawn the server's instances through their PC class factories, and verify source meshes, console associations and materials. A dynamic spawn header overrides the factory's persistent-actor defaults: the authored PS2 instances can have `bNoDelete=false` while the PC class has `bNoDelete=true`. Remote objective startup waits for the initial profile instead of replacing the source vial with the PC disk. Other tests cycle to the fifth gadget, invoke the owning controller's actual alternate-fire input, and check placement, charge replication, destruction and the three original effect components.

Content validation separately checks the recovered package bodies, source mesh triangles and textures, source UI pixels, native named-world loading, and gameplay. A successful conversion or unit test alone does not establish visual or match parity.

The independently decoded emitter-reference JSON stays in ignored `local/ps2/original-modem-effect.json`, following the repository's source-data rules. `OPENSCCT_PS2_MODEM_REFERENCE` can name another local capture. Its property-parity test explicitly skips when that original reference is absent; the synthetic gameplay and network tests do not require it.
