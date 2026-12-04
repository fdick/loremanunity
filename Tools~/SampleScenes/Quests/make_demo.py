"""
Writes the demo build of the Quests sample (a Loreman project of its own, quests only) as Documentation~/BUILD_FORMAT.md says:

    python make_demo.py "<package>/Samples~/Quests/QuestTown.lorebuild"

The scene names the chains and quests by the ids made here: after changing them, generate the scene again.
"""
import hashlib
import io
import json
import struct
import sys
import uuid
import zipfile

PROJECT = uuid.UUID('7c1f0d52-9a3e-4c8b-9b51-2f6d4a8e0000')


def qid(chain, n):
    return uuid.UUID('7c1f0d52-9a3e-4c8b-9b51-2f6d4a8e%d%03d' % (chain, n))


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
    n = struct.unpack('<q', hashlib.sha256(key.encode('utf-8')).digest()[:8])[0] & 0x7FFFFFFFFFFFFFFF
    return n or 1


english, russian = {}, {}


def text(kind, ident, part, pair):
    if not pair:
        return 0
    key = '%s:%s:%s' % (kind, ident, part)
    english[key], russian[key] = pair
    return key_id(key)


def quest(ident, name, description=None, optional=False, manual=False, note=''):
    return dict(id=ident, name=name, description=description, flags=(1 if optional else 0) | (4 if manual else 0), note=note)


CHAINS = [
    dict(
        id=qid(1, 0),
        name=('The sealed gate', 'Запечатанные ворота'),
        description=('Find a way out of the town.', 'Найдите выход из города.'),
        quests=[
            quest(qid(1, 1), ('Meet the guard', 'Встретить стража'), ('The guard knows why the gate is shut.', 'Страж знает, почему ворота закрыты.')),
            quest(qid(1, 2), ('Search the market', 'Обыскать рынок'), ('Somebody there has seen the seal.', 'Кто-то там видел печать.')),
            quest(qid(1, 3), ('Look into the well', 'Заглянуть в колодец'), ('Something shines at the bottom.', 'На дне что-то блестит.')),
            quest(qid(1, 4), ('Open the gate', 'Открыть ворота'), ('Bring both halves of the seal to the gate.', 'Принесите обе половины печати к воротам.')),
            quest(qid(1, 5), ('Feed the cat', 'Покормить кота'), ('Nobody asked you to. Do it anyway.', 'Никто не просил. И всё же покормите.'), optional=True, manual=True),
        ],
        links=[(0, 1, 0), (0, 2, 0), (0, 4, 0), (1, 3, 0), (2, 3, 0)],
    ),
    dict(
        id=qid(2, 0),
        name=('An urgent letter', 'Срочное письмо'),
        description=('It has to arrive in time.', 'Оно должно прийти вовремя.'),
        quests=[
            quest(qid(2, 1), ('Deliver the letter', 'Доставить письмо'), ('Hand it over before the time runs out.', 'Отдайте его, пока не вышло время.'), note='timer: 10 s'),
            quest(qid(2, 2), ('Collect your pay', 'Получить плату'), ('The post office pays for a letter that arrived.', 'Почта платит за доставленное письмо.')),
            quest(qid(2, 3), ('Apologise to the sender', 'Извиниться перед отправителем'), ('Go back to the post office.', 'Вернитесь на почту.')),
        ],
        links=[(0, 1, 0), (0, 2, 1)],
    ),
]


def catalog():
    out = bytearray(b'LQST\x01') + varint(len(CHAINS))
    for c in CHAINS:
        out += c['id'].bytes_le
        out += struct.pack('<qq', text('questchain', c['id'], 'name', c['name']), text('questchain', c['id'], 'description', c['description']))
        out += varint(len(c['quests']))
        for q in c['quests']:
            body = q['id'].bytes_le
            body += struct.pack('<qq', text('quest', q['id'], 'name', q['name']), text('quest', q['id'], 'description', q['description']))
            body += bytes([q['flags']]) + string(q['note'])
            out += varint(len(body)) + body
        out += varint(len(c['links']))
        for f, t, w in sorted(c['links']):
            out += varint(f) + varint(t) + bytes([w])
    return bytes(out)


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


def main(path):
    cat = catalog()
    parts = {'quests/quests.bin': cat, 'texts/en/quests.bin': table(english), 'texts/ru/quests.bin': table(russian)}
    count = sum(len(c['quests']) for c in CHAINS)
    manifest = {
        'format': 'loreman.build', 'formatVersion': 2, 'projectId': str(PROJECT), 'projectName': 'Quest Town',
        'contentHash': '', 'baseLanguage': 'en',
        'languages': [{'code': code, 'total': len(english), 'translated': len(english), 'stale': 0} for code in ('en', 'ru')],
        'speakers': [], 'groups': [], 'dialogues': [],
        'quests': {'catalog': 'quests/quests.bin', 'hash': digest(cat, parts['texts/en/quests.bin'], parts['texts/ru/quests.bin']),
                   'chains': len(CHAINS), 'count': count, 'texts': len(english)},
    }
    hashed = [json.dumps(manifest, ensure_ascii=False).encode('utf-8')]
    for name in sorted(parts):
        hashed += [name.encode('utf-8'), parts[name]]
    manifest['contentHash'] = digest(*hashed)
    manifest['builtAt'] = '2026-12-04T12:00:00+00:00'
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
    print(path, len(buffer.getvalue()), 'bytes;', count, 'quests;', len(english), 'texts')


if __name__ == '__main__':
    main(sys.argv[1])
