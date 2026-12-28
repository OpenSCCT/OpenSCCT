# Encrypted connections and paths

An intentional OpenSCCT deviation. The original game sends everything readable. OpenSCCT encrypts and authenticates all
game traffic between a player and a host over UDP. This includes logins, passwords, tickets, moves, chat and voice. It
also covers the way through the master's relay.

Code: `src/OpenScct.Net/Transport` (`SecureHandshake`, `PacketCipher`, `SecureLinks`, `HostIdentity`, `NetPath`,
`LiteNetLibTransport`). Tests: `SecureLinkTests`, `ConnectionAdmissionTests`, `NatTraversalTests`.

## What it protects against

| Someone who | Result |
|---|---|
| reads the traffic (Wi-Fi, provider, the relay) | sees sizes, times and addresses, no content |
| changes, repeats or invents packets | they are dropped and counted, the connection goes on |
| sits between a player and a listed host | cannot: the master names the host's key and the game takes no other |
| sits between a player and an address the player typed, or a LAN game | can, on the first visit. The game notes the key and its connect log says when it changed |
| records traffic and steals the host's key later | cannot read the recording: every connection has new keys |
| sends hellos with forged addresses | gets an answer about a ninth as long as his packet, and no memory or arithmetic is spent |
| sits on the way and drops packets | can stop the game. No protocol prevents that |

The master is trusted to name the right key. Its HTTPS protects the answer. Server info queries, LAN search, the master's
probes, NAT punches and the relay's own headers stay readable. They carry nothing secret. Players on the host's own PC
come over the loopback transport, which is not encrypted.

## Keys

- A host has a lasting P-256 key in `host-key.pem` in the OpenSCCT folder of the user's local application data. It is made
  on the first start. Its fingerprint is the SHA-256 of the public key (X, then Y) in hex. A host that cannot write the
  file uses a key for this run only.
- The heartbeat carries the fingerprint (`hostKey`). The join answer hands it on. Both fields are optional: with an older
  master or host the player connects encrypted and takes the key that comes.
- `known-hosts.txt` beside the key holds the keys of typed addresses, at most 500. It never blocks a join and never asks.

## Handshake

The NX pattern of the Noise framework with P-256, SHA-256 and the picked cipher. All primitives are .NET's own. The
protocol name is `OpenSCCT_NX_P256_AEAD_SHA256_1`.

1. Hello, 240 bytes: kind `1F`, then the core (version, offered ciphers, link id, the client's new key), then a cookie, then
   padding.
2. Cookie answer (`3F`), 27 bytes, to an address that has not shown a valid cookie. The server keeps nothing. The client sends
   the hello again with the cookie. A hello from the relay needs none, since the relay proved the address.
3. Answer (`5F`), 167 bytes: version, cipher, the server's new key, the server's lasting key sealed, the server's link id
   sealed. Every byte of both messages is in the hash the seals depend on.
4. Refusal (`7F`): a reason as text and whether the versions differ.

The first two datagrams of the game wait for the answer and leave with it. A direct connection takes two round trips, as
it did before encryption. A relayed one takes one more than before. Lost messages are sent again and duplicates get
the same answer.

The client offers the ciphers its machine has. The server takes ChaCha20-Poly1305 when both have it and AES-256-GCM
otherwise. Windows 10 has no ChaCha20-Poly1305.

## Packets

`kind, link id (2), counter (2), ciphertext, tag (16)`. Kind `9F` is a game datagram, `BF` a control message.

- 21 bytes more than the datagram, 20 more than before. A datagram has at most 1176 bytes, so a packet has at most 1197.
- Each direction has its own key. The counter has 64 bits and starts at 0. The packet carries its low 16 and the
  receiver works out the rest. A link ends before 2^48 packets.
- The nonce is four zero bytes and the counter. The first five bytes are authenticated.
- A window of 2048 packets takes each counter once in any order.
- Sealing and opening allocate nothing.

Control messages: probe, probe answer, close, loading beat.

## Paths

A connection has up to eight paths: LAN address, public address, the outside port the introducer saw, a router's port
mapping, IPv6 addresses, a punched address and the relay. The client says hello on all of them with the same key. The
first answer wins. Direct paths have 0.6 s of a start before the relay, or none when the master knows that the host is
only reachable through the relay.

A master from before the keys and further addresses works as well (`OldMasterTests`, with `SVM_OLD_MASTER` naming that
release's `svm-master.dll`). Players then take the key that comes.

Then the client probes the other paths: four times a second for ten seconds, once a second for two minutes while the relay
is in use, every 15 s after that. It moves

- from the relay to a direct path after three answers in a row, if that is at most 20 ms slower;
- between direct paths in the first ten seconds, if the other is faster by a tenth and by 5 ms;
- to any path that answers when nothing came over the one in use for a second.

The server follows the client. A genuine packet from a new address (a router restart, Wi-Fi to mobile) makes the server ask
that address first. It sends the game there only after the answer. Until then the old address keeps getting it.

## Other versions

The low five bits of every kind are a value LiteNetLib does not use, so older builds ignore these packets.

- An old game asks a new server with LiteNetLib's request. It is told that its version differs, or it gets in far
  enough for its login to be answered that way. Four such connections at most, two for one address.
- A new game that hears nothing for a second asks with that request whether an old server is there. The request holds
  nothing private. The player reads the message about the version.
- Over the relay an old server cannot be asked. After three seconds without an answer the game compares the version the
  master listed.

## Limits

| Limit | Value |
|---|---|
| key agreements at once | 8, on pool threads |
| hellos waiting for their turn | 256 |
| paths of a connection | 8 |
| forged packets a connection opens in a second, from unknown addresses | 64 |
| silence that ends a connection | 30 s |

Each counts in `NetGuardStats` where it acts: `HandshakeInvalid`, `HandshakeQueue`, `WrongHost`, `ForgedPacket`,
`RepeatedPacket`, `AddressChecked`. The last two also count for honest players: networks repeat packets and routers restart.
