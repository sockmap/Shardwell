# Repository format, version 1

All integers are little endian. Ids are 32 bytes and written as 64 lowercase hex digits.

```
config.json            settings and the wrapped data key
lock                   empty file, held open while a command runs
staging/*.tmp          unfinished objects, safe to delete when nothing is running
packs/ab/<id>          file chunks and folder listings, "ab" is the start of the id
indexes/<id>           which pack holds which blob
snapshots/<id>         one file per snapshot
```

## Keys

| Key | Derivation |
| --- | --- |
| Password key | PBKDF2-HMAC-SHA512 over the UTF-8, NFC-normalised password, with the stored salt and iterations, 32 bytes |
| Data key | 32 random bytes, stored only wrapped by the password key |
| Object key | HKDF-SHA256(data key, salt = object id, info = `shardwell/v1/object/<pack, index or snapshot>`) |
| Blob id key | HKDF-SHA256(data key, no salt, info = `shardwell/v1/blob-id`) |
| Boundary table | HKDF-SHA256(data key, no salt, info = `shardwell/v1/chunk-boundaries`), 2048 bytes read as 256 integers |

`wrappedKey` is AES-256-GCM ciphertext followed by its 16 byte tag. The nonce is zero, because every wrap uses a new random salt and so a new password key. The associated data is `config.json` itself with `wrappedKey` and `checksum` set to empty strings. `checksum` is the SHA-256 of the file with `checksum` empty. It separates accidental damage from a wrong password. The file is compact JSON in fixed field order, and any other spelling is rejected.

## Nonces

Every pack, index and snapshot has a random 256-bit id and is encrypted under a key derived from that id. Inside one object the nonce is four zero bytes and a 64-bit counter. The counter is the section number, the pack footer uses the highest value. Objects are never appended to or rewritten after they are finished, so a nonce repeats under one key only if two random 256-bit ids collide.

## Objects

Each object starts with 8 bytes: `SHWL`, format version 1, kind (1 pack, 2 index, 3 snapshot), two zero bytes. This header is the associated data of every section. A section is AES-256-GCM ciphertext followed by its tag.

Encoded content is one byte (0 stored, 1 Brotli) followed by the data.

**Pack**: header, one section per blob, footer section, 4 byte footer section length. The footer lists a 4 byte count and per blob: kind (1 byte, 1 data, 2 folder listing), blob id (32), section length (4), original length (4). Blobs follow each other without gaps, so offsets are sums of the lengths.

**Index**: header and one section holding a 4 byte original length and encoded content. Content: count and ids of superseded indexes, then count of packs, each with its id and the same entry list as its footer. An index that another index supersedes is ignored.

**Snapshot**: header and one section in the same layout. Content is JSON: `created`, `host`, `sources`, `tags`, `tree`, `totals`, `issues`.

**Folder listing**: JSON with `entries` sorted by UTF-16 code unit. Fields: `name`, `kind` (`File`, `Directory`, `Link`), `modified`, `size`, `readOnly`, `hidden`, `chunks`, `tree`, `target`, `targetIsDirectory`. Default values are left out.

A blob id is HMAC-SHA256(blob id key, kind byte, content). Readers check it after decryption.

## Chunk boundaries

A gear hash is used: `hash = (hash << 1) + table[byte]`, 64-bit. Cutting starts after the minimum size, with the hash warmed up on the preceding bytes. A cut happens when the top `log2(average) + 2` bits are zero before the average size, and the top `log2(average) - 2` bits after it. Chunks never exceed the maximum. Defaults: 256 KiB, 1 MiB, 4 MiB.

## Order of writes

Objects are written to `staging`, flushed to disk and renamed into place.

- Backup: packs, then the index, then the snapshot. An index may also be written early during long runs. Unfinished work is never referenced by a snapshot.
- Prune: rewritten packs, then one new index that supersedes the old ones, then deletion of old indexes, then deletion of old packs. Prune stops before changing anything if a snapshot, folder listing or needed chunk is unreadable or missing.
