"""
Writes the demo build of the NPC Talk sample (a Loreman project of its own: one dialogue and one quest chain) as Documentation~/BUILD_FORMAT.md says:

    python make_demo.py "<package>/Samples~/NpcTalk/NpcTalk.lorebuild"

The sample's code names the dialogue, the chain and the quest by the ids made here (NpcTalkDemo.cs): after changing them, change both.
"""
import hashlib
import io
import json
import struct
import sys
import uuid
import zipfile

PROJECT = uuid.UUID('4e7a1c30-5b2d-4f6e-8a19-3c0d9e5b7a00')
SPEAKER = uuid.UUID('4e7a1c30-5b2d-4f6e-8a19-3c0d9e5b7a10')
DIALOGUE = uuid.UUID('4e7a1c30-5b2d-4f6e-8a19-3c0d9e5b7a20')
CHAIN = uuid.UUID('4e7a1c30-5b2d-4f6e-8a19-3c0d9e5b7a30')
QUEST = uuid.UUID('4e7a1c30-5b2d-4f6e-8a19-3c0d9e5b7a31')

LINES = [
    (uuid.UUID('4e7a1c30-5b2d-4f6e-8a19-3c0d9e5b7a21'), 'Good day, traveller! You have a kind face.', 'Добрый день, путник! У вас доброе лицо.'),
    (uuid.UUID('4e7a1c30-5b2d-4f6e-8a19-3c0d9e5b7a22'), 'I wrote a letter to my sister, but my knees are not what they were.', 'Я написал письмо сестре, но мои колени уже не те.'),
    (uuid.UUID('4e7a1c30-5b2d-4f6e-8a19-3c0d9e5b7a23'), 'Would you take it to the post office? I will not forget it.', 'Не отнесёте ли вы его на почту? Я этого не забуду.'),
]


def varint(n):
    out = bytearray()
    while n >= 0x80:
        out.append((n & 0x7F) | 0x80)
        n >>= 7
    out.append(n)
    return bytes(out)


def string(s):
    b = s.encode('utf-8')
    return varint(len(b)) + b


def key_id(key):
    n = struct.unpack('<q', hashlib.sha256(key.encode('utf-8')).digest()[:8])[0] & 0x7FFFFFFF_FFFFFFFF
    return n or 1


def table(texts):
    out = bytearray(b'LSTR\x01') + varint(len(texts))
    for key in sorted(texts):
        out += struct.pack('<q', key_id(key)) + string(key) + string(texts[key])
    return bytes(out)


def digest(*parts):
    h = hashlib.sha256()
    for p in parts:
        h.update(p)
    return h.hexdigest()[:32]


def graph():
    # a straight line of three lines said by one speaker (a ref is an index plus one)
    out = bytearray(b'LDLG\x02') + DIALOGUE.bytes_le + varint(1) + varint(len(LINES))
    for i, (ident, _, _) in enumerate(LINES):
        out += bytes([0]) + ident.bytes_le + varint(1) + struct.pack('<qq', key_id('node:%s' % ident), 0) + string('')
        out += varint(i + 2 if i + 1 < len(LINES) else 0) + struct.pack('<q', 0)
    return bytes(out)


def quests(en, ru):
    def both(key, a, b):
        en[key], ru[key] = a, b
        return key_id(key)
    out = bytearray(b'LQST\x01') + varint(1) + CHAIN.bytes_le
    out += struct.pack('<qq', both('questchain:%s:name' % CHAIN, 'A favour for the villager', 'Услуга селянину'),
                       both('questchain:%s:description' % CHAIN, 'Do something kind.', 'Сделайте доброе дело.'))
    body = QUEST.bytes_le
    body += struct.pack('<qq', both('quest:%s:name' % QUEST, 'Deliver the letter', 'Доставить письмо'),
                        both('quest:%s:description' % QUEST, "Take the villager's letter to the post office.", 'Отнесите письмо селянина на почту.'))
    body += bytes([0]) + string('')
    out += varint(1) + varint(len(body)) + body
    out += varint(0) # no links: the only quest has no quest before it, so it starts with the chain
    return bytes(out)


def main(path):
    node_en = {'node:%s' % i: e for i, e, _ in LINES}
    node_ru = {'node:%s' % i: r for i, _, r in LINES}
    speaker_key = 'speaker:%s:name' % SPEAKER
    speakers_en, speakers_ru = {speaker_key: 'Villager'}, {speaker_key: 'Селянин'}
    quest_en, quest_ru = {}, {}
    cat = quests(quest_en, quest_ru)
    g = graph()
    did = DIALOGUE.hex
    parts = {
        'dialogues/%s.bin' % did: g,
        'texts/en/%s.bin' % did: table(node_en), 'texts/ru/%s.bin' % did: table(node_ru),
        'texts/en/speakers.bin': table(speakers_en), 'texts/ru/speakers.bin': table(speakers_ru),
        'quests/quests.bin': cat, 'texts/en/quests.bin': table(quest_en), 'texts/ru/quests.bin': table(quest_ru),
    }
    total = len(node_en) + len(speakers_en) + len(quest_en)
    manifest = {
        'format': 'loreman.build', 'formatVersion': 2, 'projectId': str(PROJECT), 'projectName': 'NPC Talk',
        'contentHash': '', 'baseLanguage': 'en',
        'languages': [{'code': code, 'total': total, 'translated': total, 'stale': 0} for code in ('en', 'ru')],
        'speakers': [{'id': str(SPEAKER), 'color': '#e0b050', 'nameKey': key_id(speaker_key), 'noteKey': 0}],
        'groups': [],
        'dialogues': [{
            'id': str(DIALOGUE), 'name': 'The villager\'s letter', 'graph': 'dialogues/%s.bin' % did,
            'hash': digest(g, parts['texts/en/%s.bin' % did], parts['texts/ru/%s.bin' % did]),
            'nodes': len(LINES), 'texts': len(LINES), 'audio': [],
        }],
        'quests': {'catalog': 'quests/quests.bin', 'hash': digest(cat, parts['texts/en/quests.bin'], parts['texts/ru/quests.bin']),
                   'chains': 1, 'count': 1, 'texts': len(quest_en)},
    }
    hashed = [json.dumps(manifest, ensure_ascii=False).encode('utf-8')]
    for name in sorted(parts):
        hashed += [name.encode('utf-8'), parts[name]]
    manifest['contentHash'] = digest(*hashed)
    manifest['builtAt'] = '2026-12-07T12:00:00+00:00'
    buffer = io.BytesIO()
    with zipfile.ZipFile(buffer, 'w') as z:
        def add(name, data):
            info = zipfile.ZipInfo(name, (2020, 1, 1, 0, 0, 0))
            info.compress_type = zipfile.ZIP_DEFLATED
            z.writestr(info, data)
        add('manifest.json', json.dumps(manifest, ensure_ascii=False, indent=2).encode('utf-8'))
        for name in sorted(parts):
            add(name, parts[name])
    open(path, 'wb').write(buffer.getvalue())
    print(path, len(buffer.getvalue()), 'bytes;', len(LINES), 'lines; 1 quest')


if __name__ == '__main__':
    main(sys.argv[1])
