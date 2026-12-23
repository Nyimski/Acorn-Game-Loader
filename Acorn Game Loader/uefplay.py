import sounddevice as sd
import numpy as np
import gzip
import struct
import argparse
import io
import time
import os
from bisect import bisect_left

# === UEF Chunk handling ===
SUPPORTED_CHUNKS = {
    0x0100: 'Implicit start/stop bit tape data block',
    0x0104: 'Defined tape format data block',
    0x0110: 'Carrier tone',
    0x0111: 'Carrier tone with dummy byte',
    0x0112: 'Integer gap',
    0x0114: 'Security cycles (approximate)',
    0x0116: 'Floating point gap'
}

# Control file paths
current_block_file = os.path.join(os.getenv("TEMP"), "current_block.txt")
total_blocks_file = os.path.join(os.getenv("TEMP"), "total_blocks.txt")
next_block_file = os.path.join(os.getenv("TEMP"), "next_block.txt")
# Written when the tape stops by itself between the files of a multi-part tape;
# holds which stop it is (1 for the first), so the app can say what to type next
tape_stop_file = os.path.join(os.getenv("TEMP"), "tape_stop.txt")
TAPE_STOP = 0xFFFE      # a chunk that stops the tape rather than playing anything

# Constants
BAUD = 1200
CARRIER_FREQ = BAUD * 2  # 2400Hz
SAMPLE_RATE = 44100
SAMPLES_PER_BIT = int(SAMPLE_RATE / BAUD)
SAMPLES_PER_CARRIER_CYCLE = int(SAMPLE_RATE / CARRIER_FREQ)

# === UEF Helpers ===
def is_data_block(chunk_id):
    return chunk_id in (0x0100, 0x0104)

def load_uef_file(filepath):
    try:
        with open(filepath, 'rb') as f:
            header = f.read(12)
            if header.startswith(b'UEF File!'):
                f.seek(0)
                return f
            f.seek(0)
        with gzip.open(filepath, 'rb') as f:
            header = f.read(12)
            if header.startswith(b'UEF File!'):
                f.seek(0)
                return gzip.open(filepath, 'rb')
    except:
        pass
    raise ValueError("Not a valid UEF file")

class UEFChunk:
    __slots__ = ['chunk_id', 'data', 'is_data_block', 'audio', 'baud']
    def __init__(self, chunk_id, data, audio=None, data_block=None):
        self.chunk_id = chunk_id
        self.data = data
        self.is_data_block = is_data_block(chunk_id) if data_block is None else data_block
        self.audio = audio      # sound made in advance (Atom tapes)
        self.baud = BAUD

def parse_uef(fileobj, baud=BAUD):
    """baud: the speed data blocks play at until a chunk &0117 says otherwise
    (1200 on the BBC and Electron, 300 on the Atom)."""
    chunks = []
    fileobj.read(12)  # Skip header
    while True:
        header = fileobj.read(6)
        if len(header) < 6: break
        chunk_id, length = struct.unpack('<HI', header)
        data = fileobj.read(length)
        if chunk_id == 0x0117 and len(data) >= 2:
            baud = struct.unpack('<H', data[:2])[0] or baud
        chunk = UEFChunk(chunk_id, data)
        chunk.baud = baud
        chunks.append(chunk)
    return chunks


# === Acorn Atom ===
# The Atom saves at 300 baud: a 0 is four cycles of 1200 Hz and a 1 is eight
# cycles of 2400 Hz. Each byte is a start bit, eight data bits (lowest first) and
# stop bits. A block is '****', the name and &0D, a flag, the block number, the
# length - 1, the run and load addresses (high bytes first), up to 256 bytes of
# data and a checksum: the sum of every byte from the first '*' to the last data
# byte. A sine wave at 0.9 is what loaded on a real Atom in testing.
ATOM_BAUD = 300
ATOM_SAMPLES_PER_BIT = round(SAMPLE_RATE / ATOM_BAUD)      # 147
ATOM_VOLUME = 0.9
ATOM_FIRST_LEADER = 4.0     # seconds of 2400 Hz before a file's first block
ATOM_BLOCK_LEADER = 2.0     # before each later block
ATOM_HEADER_GAP = 0.5       # between a block's header and its data
ATOM_TRAILER = 1.0


def atom_bit_wave(cycles, samples):
    t = (np.arange(samples) + 0.5) * cycles / samples
    return (ATOM_VOLUME * np.sin(2 * np.pi * t)).astype(np.float32)


ATOM_BITS = {baud: {0: atom_bit_wave(1200 // baud, round(SAMPLE_RATE / baud)),
                    1: atom_bit_wave(2400 // baud, round(SAMPLE_RATE / baud))}
             for baud in (300, 1200)}


def atom_bytes(values, baud=ATOM_BAUD):
    bits = ATOM_BITS.get(baud, ATOM_BITS[ATOM_BAUD])
    one_byte = []
    for value in values:
        for bit in [0] + [(value >> i) & 1 for i in range(8)] + [1, 1]:
            one_byte.append(bits[bit])
    return np.concatenate(one_byte) if one_byte else np.zeros(0, dtype=np.float32)


LEADER = 1.0     # Short Leader: the share of each lead tone played (Tape options)
SINE = False     # BBC and Electron: sine wave instead of square (the Atom is always sine)


def leader_seconds(seconds):
    """A lead tone's length after Short Leader, never under half a second."""
    return max(seconds * LEADER, min(seconds, 0.5))


def leader_cycles(cycles, per_second=2400):
    """A carrier chunk's cycles after Short Leader: short tones between blocks stay."""
    return max(int(cycles * LEADER), min(cycles, per_second // 2))


def atom_tone(seconds):
    """2400 Hz carrier, made of whole 1 bits so it joins the data smoothly."""
    count = int(round(seconds * ATOM_BAUD))
    return np.tile(ATOM_BITS[ATOM_BAUD][1], count) if count else np.zeros(0, dtype=np.float32)


def atom_carrier_cycles(cycles):
    samples = int(round(cycles * SAMPLE_RATE / CARRIER_FREQ))
    return atom_bit_wave(cycles, samples) if samples else np.zeros(0, dtype=np.float32)


def atom_tape_name(name):
    clean = ''.join(c for c in name.upper() if 32 <= ord(c) < 127 and c != '"').strip()
    return (clean or 'FILE')[:13]


def read_atm(path):
    """An ATM file (as AtoMMC and emulators keep Atom programs, often with no
    extension): a 16-byte name, then load, run and length (low bytes first), then
    the program."""
    with open(path, 'rb') as f:
        raw = f.read()
    if len(raw) < 22:
        raise ValueError('Not a valid ATM file')
    load, run, length = struct.unpack('<HHH', raw[16:22])
    if len(raw) < 22 + length:
        raise ValueError('The ATM file is shorter than its header says')
    name = raw[:16].split(b'\0')[0].decode('latin-1')
    if not name.strip():
        name = os.path.splitext(os.path.basename(path))[0]
    return atom_tape_name(name), load, run, raw[22:22 + length]


def atom_blocks(name, load, run, data):
    """The (header, data, checksum) of each block of an Atom file, as the Atom saves it."""
    pieces = [data[at:at + 256] for at in range(0, len(data), 256)] or [b'']
    blocks = []
    for number, piece in enumerate(pieces):
        flag = (0x80 if number < len(pieces) - 1 else 0) | (0x40 if piece else 0) | (0x20 if number else 0)
        header = (b'****' + name.encode('ascii') + b'\r' + bytes([flag]) + struct.pack('>H', number) +
                  bytes([(len(piece) - 1) & 0xFF]) + struct.pack('>HH', run, (load + number * 256) & 0xFFFF))
        blocks.append((header, piece, sum(header + piece) & 0xFF))
    return blocks


def atom_chunks(path):
    """An ATM file as a tape: one data block of sound per Atom block, each with
    its own lead tone so Rewind and Jump start a block cleanly."""
    name, load, run, data = read_atm(path)
    chunks = [UEFChunk(0x0112, b'', generate_silence(0.5), False)]
    for number, (header, piece, checksum) in enumerate(atom_blocks(name, load, run, data)):
        sound = np.concatenate([atom_tone(leader_seconds(ATOM_FIRST_LEADER if number == 0 else ATOM_BLOCK_LEADER)),
                                atom_bytes(header), atom_tone(ATOM_HEADER_GAP),
                                atom_bytes(piece + bytes([checksum]))])
        chunks.append(UEFChunk(0x0100, b'', sound, True))
    chunks.append(UEFChunk(0x0110, b'', np.concatenate([atom_tone(ATOM_TRAILER), generate_silence(1.0)]), False))
    return chunks



# === Acorn Atom fast load ===
# A small 6502 loader goes first as an ordinary Atom file with the game's own name,
# so *RUN"NAME" loads it at normal speed. It then reads the game much faster by
# timing the tape input (bit 5 of #B002): each bit is one whole square-wave cycle,
# short for a 0 and long for a 1, lowest bit first, timed as two halves so it works
# whichever way up the signal is. Each block is a lead of short cycles, one very
# long sync cycle, the block number, up to 256 bytes and a checksum (block number
# plus data). A block that fails is waited for again, so Rewind then Play sends it
# again. When all are in, the loader jumps to the game's run address, as *RUN does.

# --- a tiny assembler -----------------------------------------------------------
OPC = {
    ('php', None): 0x08, ('plp', None): 0x28, ('sei', None): 0x78, ('clc', None): 0x18,
    ('inx', None): 0xE8, ('iny', None): 0xC8, ('txa', None): 0x8A, ('rts', None): 0x60,
    ('lda', '#'): 0xA9, ('lda', 'abs'): 0xAD, ('ldx', '#'): 0xA2, ('ldy', '#'): 0xA0, ('cpy', '#'): 0xC0,
    ('sta', 'abs'): 0x8D, ('sta', 'absy'): 0x99, ('and', '#'): 0x29, ('cmp', '#'): 0xC9,
    ('cmp', 'abs'): 0xCD, ('cpy', 'abs'): 0xCC, ('adc', 'abs'): 0x6D, ('inc', 'abs'): 0xEE,
    ('ror', 'abs'): 0x6E, ('jsr', 'abs'): 0x20, ('jmp', 'abs'): 0x4C, ('sta', 'zp'): 0x85,
    ('beq', 'rel'): 0xF0, ('bne', 'rel'): 0xD0, ('bcc', 'rel'): 0x90, ('bcs', 'rel'): 0xB0,
}
SIZE = {None: 1, '#': 2, 'zp': 2, 'abs': 3, 'absy': 3, 'rel': 2}


def assemble(lines, base):
    """lines: label strings and (op, mode, operand) tuples; operands may be label
    names, 'label+n', or numbers. Returns (bytes, labels)."""
    labels, at = {}, base
    for item in lines:
        if isinstance(item, str):
            labels[item] = at
        elif item[0] == 'byte':
            at += 1
        else:
            at += SIZE[item[1]]

    def value(operand):
        if isinstance(operand, int):
            return operand
        name, _, plus = operand.partition('+')
        return labels[name] + (int(plus) if plus else 0)

    out = bytearray()
    for item in lines:
        if isinstance(item, str):
            continue
        if item[0] == 'byte':
            out.append(item[1] & 0xFF)
            continue
        op, mode = item[0], item[1]
        out.append(OPC[(op, mode)])
        if mode in ('#', 'zp'):
            out.append(value(item[2]) & 0xFF)
        elif mode in ('abs', 'absy'):
            v = value(item[2])
            out += bytes([v & 0xFF, v >> 8 & 0xFF])
        elif mode == 'rel':
            offset = value(item[2]) - (base + len(out) + 1)
            if not -128 <= offset <= 127:
                raise ValueError('branch out of range')
            out.append(offset & 0xFF)
    return bytes(out), labels


def loader(base, segments, run, threshold, sync, progress, basic_top=None, text_page=None):
    """segments: (load address, length) of each file, in tape order. The loader
    takes them one after another, so a game in parts (*LOAD one, then *RUN the
    next) comes in on one fast tape, then it starts the way the last file starts.
    basic_top: for a BASIC program, the address just past its end. The loader
    then does what LOAD does before running it: sets the text page (?18), TOP
    (#0D,#0E) and the free space pointer (#23,#24). *RUN alone leaves those as they
    were, which is why BASIC games stop with errors when started that way."""
    if basic_top is None:
        finish = [('plp', None), ('jmp', 'abs', run)]
    else:
        # then RUN is typed for BASIC, as the Atom Software Archive's own menu
        # does it: "RUN" and a return in the line buffer at #100, run from #C2D5
        finish = [('plp', None),
                  ('lda', '#', basic_top & 0xFF), ('sta', 'zp', 0x0D), ('sta', 'zp', 0x23),
                  ('lda', '#', basic_top >> 8), ('sta', 'zp', 0x0E), ('sta', 'zp', 0x24),
                  ('lda', '#', text_page), ('sta', 'zp', 0x12),
                  ('lda', '#', ord('R')), ('sta', 'abs', 0x0100), ('lda', '#', ord('U')), ('sta', 'abs', 0x0101),
                  ('lda', '#', ord('N')), ('sta', 'abs', 0x0102), ('lda', '#', 13), ('sta', 'abs', 0x0103),
                  ('jmp', 'abs', BASIC_COMMAND)]
    # block numbers run on from one file to the next, so each block is only
    # ever taken in its right place
    each, first = [], 0
    for load, length in segments:
        blocks = max(1, (length + 255) // 256)
        each += [('lda', '#', load & 0xFF), ('sta', 'abs', 'dst+1'),
                 ('lda', '#', load >> 8), ('sta', 'abs', 'dst+2'),
                 ('lda', '#', (first + blocks - 1) & 0xFF), ('sta', 'abs', 'last'),
                 ('lda', '#', length & 0xFF), ('sta', 'abs', 'lastlen'),
                 ('jsr', 'abs', 'file')]
        first += blocks
    code = [
        'start', ('php', None), ('sei', None),
        ('lda', '#', 0), ('sta', 'abs', 'blk'),
        *each,
        *finish,
        # one file: its blocks in turn, to dst
        'file', ('lda', '#', 0), ('sta', 'abs', 'len'),
        ('lda', 'abs', 'blk'), ('cmp', 'abs', 'last'), ('bne', 'rel', 'hunt'),
        ('lda', 'abs', 'lastlen'), ('sta', 'abs', 'len'),
        # the sync is one very long cycle: its first half is found, its second skipped
        # and only after at least 64 ordinary halves, so silence or noise before the
        # lead tone is never taken for it
        'hunt', ('ldy', '#', 0),
        'hl', ('ldx', '#', 0), ('jsr', 'abs', 'half'), ('cmp', '#', sync), ('bcs', 'rel', 'long'),
        ('iny', None), ('bne', 'rel', 'hl'), ('ldy', '#', 0xFF), ('bne', 'rel', 'hl'),
        'long', ('cpy', '#', 64), ('bcc', 'rel', 'hunt'),
        ('ldx', '#', 0), ('jsr', 'abs', 'half'),
        ('jsr', 'abs', 'getbyte'), ('cmp', 'abs', 'blk'), ('bne', 'rel', 'hunt'),
        ('sta', 'abs', 'sum'), ('ldy', '#', 0),
        'data', ('jsr', 'abs', 'getbyte'),
        'dst', ('sta', 'absy', 0xFFFF),
        ('clc', None), ('adc', 'abs', 'sum'), ('sta', 'abs', 'sum'),
        ('iny', None), ('cpy', 'abs', 'len'), ('bne', 'rel', 'data'),
        ('jsr', 'abs', 'getbyte'), ('cmp', 'abs', 'sum'), ('bne', 'rel', 'hunt'),
        ('inc', 'abs', 'dst+2'), ('inc', 'abs', progress if progress else 'byte'),
        ('lda', 'abs', 'blk'), ('inc', 'abs', 'blk'), ('cmp', 'abs', 'last'), ('bne', 'rel', 'file'),
        ('rts', None),
        # half a cycle: X counts 15-cycle steps until the input changes
        'half', ('lda', 'abs', 0xB002), ('and', '#', 0x20), ('sta', 'abs', 'lvl'),
        'h1', ('inx', None), ('lda', 'abs', 0xB002), ('and', '#', 0x20), ('cmp', 'abs', 'lvl'), ('beq', 'rel', 'h1'),
        ('txa', None), ('rts', None),
        # a byte: eight whole cycles, lowest bit first; a long cycle is a 1
        'getbyte', ('lda', '#', 0x80), ('sta', 'abs', 'byte'),
        'gb', ('ldx', '#', 0), ('jsr', 'abs', 'half'), ('jsr', 'abs', 'half'),
        ('cmp', '#', threshold), ('ror', 'abs', 'byte'), ('bcc', 'rel', 'gb'),
        ('lda', 'abs', 'byte'), ('rts', None),
        'blk', ('byte', 0), 'len', ('byte', 0), 'sum', ('byte', 0), 'byte', ('byte', 0), 'lvl', ('byte', 0),
        'last', ('byte', 0), 'lastlen', ('byte', 0),
    ]
    return assemble(code, base)


# --- the sound ------------------------------------------------------------------
# (short, long) whole-cycle lengths in samples at 44,100 a second
LEVELS = {1: (18, 36), 2: (12, 24), 3: (10, 20)}
LEVEL_NAMES = {1: 'Fast', 2: 'Turbo', 3: 'Ultra'}
FIRST_LEAD = 0.4     # seconds of short cycles before the first fast block
BLOCK_LEAD = 0.1


def cycle_counts(samples):
    """What the loader counts for a whole cycle of this many samples (two halves)."""
    return 1.49 * samples - 3.5


def half_counts(samples):
    return 1.49 * samples - 1.7


def thresholds(level):
    short, long_ = LEVELS[level]
    # the first bit of each byte loses about 3 counts to the work between bytes
    bit = int(round((cycle_counts(short) + cycle_counts(long_) - 3) / 2))
    sync = int(round((half_counts(long_ / 2) + half_counts(3 * long_ / 2)) / 2))
    return bit, sync


def fast_cycles(lengths, volume=0.9):
    out = []
    for n in lengths:
        high = n // 2
        out.append(np.r_[np.full(high, volume), np.full(n - high, -volume)])
    return np.concatenate(out).astype(np.float32) if out else np.zeros(0, np.float32)


def block_lengths(level, number, piece, first):
    short, long_ = LEVELS[level]
    lead = int((FIRST_LEAD if first else BLOCK_LEAD) * 44100 / short)
    lengths = [short] * lead + [3 * long_]
    for value in bytes([number]) + piece + bytes([(number + sum(piece)) & 0xFF]):
        lengths += [long_ if value >> i & 1 else short for i in range(8)]
    lengths += [short] * 8          # a little tail so the last edge is clean
    return lengths


# Where the loader can live: the first page of text space, unless the game loads
# there, else near the top of the graphics memory (a fully expanded Atom only)
FAST_BASES = (0x2800, 0x9600)
PROGRESS = 0x801F       # top right of the screen: changes as each block arrives


def fast_base(segments, size=256):
    """segments: (load, length) pairs; a base clear of all of them, or None."""
    for base in FAST_BASES:
        if all(base + size <= load or base >= load + length for load, length in segments):
            return base
    return None


BASIC_RUN = 0xC2B2      # what Atom tapes use to start a BASIC program
BASIC_COMMAND = 0xC2D5  # BASIC runs the command line at #100 from here


def atom_basic_end(data):
    """If data is an Atom BASIC program, the offset just past its end mark (&0D,
    then a byte of &80 or more, usually &FF), else None. Machine code often follows."""
    if not data or data[0] != 0x0D:
        return None
    at = 0
    while at + 1 < len(data):
        if data[at] != 0x0D:
            return None
        if data[at + 1] & 0x80:
            return at + 2
        at = data.find(b'\r', at + 3)
        if at < 0:
            return None
    return None


TEXT_START = 0x2900     # where BASIC programs start on an expanded Atom


def atom_basic_program(load, data):
    """(text start, TOP) if the file holds a BASIC program, else None: either the
    file starts with one, or it covers #2900 and one starts there (data in front,
    as some archive files have)."""
    end = atom_basic_end(data)
    if end is not None and load & 0xFF == 0:
        return load, load + end
    if load < TEXT_START < load + len(data):
        end = atom_basic_end(data[TEXT_START - load:])
        if end is not None:
            return TEXT_START, TEXT_START + end
    return None


def atom_fast_chunks(paths, level):
    """ATM files as one fast-load tape, or None if the game leaves no room for the
    loader. Several files are a game whose parts are loaded in turn and then the
    last one started: the loader takes them all, then starts it."""
    if isinstance(paths, str):
        paths = [paths]
    files = [read_atm(path) for path in paths]
    if any(not data for _, _, _, data in files):
        return None
    segments = [(load, len(data)) for _, load, _, data in files]
    if sum((length + 255) // 256 for _, length in segments) > 255:
        return None
    name, _, _, _ = files[0]
    _, load, run, data = files[-1]
    bit, sync = thresholds(level)
    progress = PROGRESS if all(not (l <= PROGRESS < l + n) for l, n in segments) else 0
    program = atom_basic_program(load, data)
    if program is not None:
        text, top = program
        build = lambda base: loader(base, segments, BASIC_RUN, bit, sync, progress, top, text >> 8)
    else:
        build = lambda base: loader(base, segments, run, bit, sync, progress)
    size = len(build(FAST_BASES[0])[0])
    base = fast_base(segments, size)
    if base is None:
        return None
    code, labels = build(base)
    chunks = [UEFChunk(0x0112, b'', generate_silence(0.5), False)]
    # the loader itself, at normal speed (two blocks when a game has many parts)
    for number, (header, piece, checksum) in enumerate(atom_blocks(name, base, base, code)):
        chunks.append(UEFChunk(0x0100, b'', np.concatenate([
            atom_tone(leader_seconds(ATOM_FIRST_LEADER if number == 0 else ATOM_BLOCK_LEADER)), atom_bytes(header),
            atom_tone(ATOM_HEADER_GAP), atom_bytes(piece + bytes([checksum]))]), True))
    number = 0
    for _, _, _, data in files:
        for at in range(0, len(data), 256):
            piece = data[at:at + 256]
            chunks.append(UEFChunk(0x0100, b'', fast_cycles(block_lengths(level, number, piece, number == 0)), True))
            number += 1
    chunks.append(UEFChunk(0x0110, b'', generate_silence(1.0), False))
    return chunks


def atom_chunk_audio(chunk):
    """An Atom UEF chunk's sound: data at the chunk's baud rate (300 unless the
    tape says otherwise), carrier as 2400 Hz sine."""
    if chunk.chunk_id == 0x0100:
        return atom_bytes(chunk.data, chunk.baud)
    if chunk.chunk_id == 0x0110 and len(chunk.data) >= 2:
        return atom_carrier_cycles(leader_cycles(struct.unpack('<H', chunk.data[:2])[0]))
    if chunk.chunk_id == 0x0111 and len(chunk.data) >= 4:
        pre, post = struct.unpack('<HH', chunk.data[:4])
        return np.concatenate([atom_carrier_cycles(pre), atom_bytes(b'\xaa', chunk.baud), atom_carrier_cycles(post)])
    if chunk.chunk_id == 0x0114 and len(chunk.data) >= 3:
        return atom_carrier_cycles(int.from_bytes(chunk.data[:3], 'little'))
    return None

# === Audio Generation ===
def generate_carrier_tone(cycles, invert=False):
    total_samples = cycles * SAMPLES_PER_CARRIER_CYCLE
    t = np.arange(total_samples)
    wave = np.sin(2 * np.pi * CARRIER_FREQ * t / SAMPLE_RATE)
    if not SINE:
        wave = np.sign(wave)
    if invert:
        wave = -wave
    return 0.5 * wave.astype(np.float32)

def generate_silence(duration_sec):
    return np.zeros(int(SAMPLE_RATE * duration_sec), dtype=np.float32)

def encode_byte(byte):
    samples = []
    # Start bit (low = 1200Hz)
    samples.append(generate_fixed_tone(BAUD, SAMPLES_PER_BIT, low=True))
    for i in range(8):
        bit = (byte >> i) & 1
        samples.append(generate_fixed_tone(BAUD, SAMPLES_PER_BIT, low=(bit==0)))
    # Stop bit (high = 2400Hz)
    samples.append(generate_fixed_tone(BAUD, SAMPLES_PER_BIT, low=False))
    return np.concatenate(samples)

def generate_fixed_tone(baud, samples_per_bit, low=True):
    freq = baud if low else baud * 2
    t = np.arange(samples_per_bit)
    wave = np.sin(2 * np.pi * freq * t / SAMPLE_RATE)
    if not SINE:
        wave = np.sign(wave)
    return 0.5 * wave.astype(np.float32)

ATOM_MODE = False
INVERT = False


def generate_chunk_audio(chunk):
    audio = chunk_audio(chunk)
    return -audio if INVERT else audio


def chunk_audio(chunk):
    if chunk.audio is not None:
        return chunk.audio
    if ATOM_MODE:
        audio = atom_chunk_audio(chunk)
        if audio is not None:
            return audio
    if chunk.chunk_id == 0x0110:  # Carrier tone
        cycles = leader_cycles(struct.unpack('<H', chunk.data[:2])[0])
        return generate_carrier_tone(cycles)
    elif chunk.chunk_id == 0x0100:  # Data block
        samples = [encode_byte(b) for b in chunk.data]
        return np.concatenate(samples) if samples else np.zeros(0, dtype=np.float32)
    elif chunk.chunk_id == 0x0112:  # Integer gap
        pause_ms = struct.unpack('<H', chunk.data[:2])[0]
        return generate_silence(pause_ms / 1000.0)
    elif chunk.chunk_id == 0x0111:  # Carrier with dummy byte
        pre_cycles, post_cycles = struct.unpack('<HH', chunk.data[:4])
        pre = generate_carrier_tone(pre_cycles)
        byte = encode_byte(0xAA)
        post = generate_carrier_tone(post_cycles)
        return np.concatenate([pre, byte, post])
    elif chunk.chunk_id == 0x0114:  # Security cycles (approx)
        cycles = int.from_bytes(chunk.data[:3], 'little')
        return generate_carrier_tone(cycles)
    elif chunk.chunk_id == 0x0116:  # Floating gap
        f = struct.unpack('<f', chunk.data[:4])[0]
        return generate_silence(f)
    return np.zeros(0, dtype=np.float32)

# === Playback Control ===
def write_block_info(current_block, total_blocks):
    try:
        with open(current_block_file, 'w') as f:
            f.write(str(current_block))
        with open(total_blocks_file, 'w') as f:
            f.write(str(total_blocks))
        with open(next_block_file, 'w') as f:
            next_block = min(current_block + 1, total_blocks - 1)
            f.write(str(next_block))
    except:
        pass

def play_audio(chunks, control_file):
    data_blocks = [i for i, chunk in enumerate(chunks) if chunk.is_data_block]
    total_data_blocks = len(data_blocks)
    write_block_info(0, total_data_blocks)

    stream = sd.OutputStream(samplerate=SAMPLE_RATE, channels=1, blocksize=1024)
    stream.start()

    current_chunk = 0
    play_pos = 0
    current_data_block_idx = 0
    paused = False

    while current_chunk < len(chunks):
        if os.path.exists(control_file):
            with open(control_file, 'r') as f:
                cmd = f.read().strip().lower()
            try:
                os.remove(control_file)
            except:
                pass

            if cmd == "pause":
                paused = True
            elif cmd == "resume":
                paused = False
            elif cmd == "stop":
                break
            elif cmd.startswith("rewind"):
                if current_data_block_idx > 0:
                    current_data_block_idx = min(current_data_block_idx, total_data_blocks) - 1
                    current_chunk = data_blocks[current_data_block_idx]
                    play_pos = 0
                    write_block_info(current_data_block_idx, total_data_blocks)
                    continue
            elif cmd.startswith("fastforward"):
                if current_data_block_idx < total_data_blocks - 1:
                    current_data_block_idx += 1
                    current_chunk = data_blocks[current_data_block_idx]
                    play_pos = 0
                    write_block_info(current_data_block_idx, total_data_blocks)
                    continue
            elif cmd.startswith("jump:"):
                try:
                    target_block = int(cmd.split(":")[1])
                    if 0 <= target_block < total_data_blocks:
                        current_data_block_idx = target_block
                        current_chunk = data_blocks[current_data_block_idx]
                        play_pos = 0
                        write_block_info(current_data_block_idx, total_data_blocks)
                        continue
                except:
                    pass

        if paused:
            time.sleep(0.1)
            continue

        chunk = chunks[current_chunk]
        if chunk.chunk_id == TAPE_STOP:
            # The next file needs its own command typed first, so stop as a
            # cassette player would and wait for Play
            try:
                with open(tape_stop_file, 'w') as f:
                    f.write(str(chunk.data[0] if chunk.data else 1))
            except OSError:
                pass
            paused = True
            current_chunk += 1
            play_pos = 0
            continue
        audio = generate_chunk_audio(chunk)
        audio_len = len(audio)

        while play_pos < audio_len:
            end_pos = min(play_pos + 1024, audio_len)
            stream.write(audio[play_pos:end_pos])
            play_pos = end_pos

            if chunk.is_data_block and play_pos == audio_len:
                # The counter shows the block now playing: once a block is done
                # that is the next one, and after the last it equals the total
                new_idx = bisect_left(data_blocks, current_chunk) + 1
                if new_idx != current_data_block_idx:
                    current_data_block_idx = new_idx
                    write_block_info(current_data_block_idx, total_data_blocks)

            if paused or os.path.exists(control_file):
                break

        current_chunk += 1
        play_pos = 0

    stream.stop()
    stream.close()

if __name__ == "__main__":
    parser = argparse.ArgumentParser(description="UEF Player with Zero-Based Data Block Navigation")
    parser.add_argument("uef_file", help="UEF file to play")
    parser.add_argument("more_files", nargs="*",
                        help="Atom: further files for the same tape, each after a stop")
    parser.add_argument("--control", default=os.path.join(os.getenv('TEMP'), 'uef_control.txt'),
                        help="Control file path")
    parser.add_argument("--atom", action="store_true",
                        help="Acorn Atom tape: 300 baud UEF, or an ATM file (with or without the .atm extension)")
    parser.add_argument("--invert", action="store_true", help="Turn the signal upside down")
    parser.add_argument("--sine", action="store_true", help="BBC and Electron: sine wave output instead of square")
    parser.add_argument("--leader", type=int, default=100,
                        help="Short Leader (test): percent of each lead tone to play, 25 to 100")
    parser.add_argument("--fast", type=int, default=0,
                        help="Atom fast load for ATM files: 0 off, 1 Fast, 2 Turbo, 3 Ultra")
    args = parser.parse_args()
    ATOM_MODE = args.atom
    INVERT = args.invert
    SINE = args.sine
    LEADER = min(100, max(25, args.leader)) / 100.0

    try:
        start_time = time.time()
        files = [args.uef_file] + (args.more_files if args.atom else [])
        chunks = []
        # A game in parts goes on one fast tape when every part is an ATM file:
        # the loader takes them all in turn, so the tape never stops between them
        if args.atom and args.fast in LEVELS and len(files) > 1:
            try:
                combined = atom_fast_chunks(files, args.fast)
            except Exception:
                combined = None
            if combined is not None:
                chunks, files = combined, []
            else:
                print("Fast load: not available for this tape, playing at normal speed")
                args.fast = 0
        for number, path in enumerate(files):
            if number > 0:
                chunks.append(UEFChunk(TAPE_STOP, bytes([number & 0xFF]), None, False))
            try:
                fileobj = load_uef_file(path)
            except ValueError:
                if not args.atom:
                    raise
                fileobj = None
            if fileobj is None:
                part = atom_fast_chunks(path, args.fast) if args.fast in LEVELS and len(files) == 1 else None
                if part is None:
                    if args.fast:
                        print("Fast load: not available for this tape, playing at normal speed")
                    part = atom_chunks(path)
            else:
                part = parse_uef(fileobj, ATOM_BAUD if args.atom else BAUD)
                fileobj.close()
            chunks += part

        data_block_count = sum(1 for c in chunks if c.is_data_block)
        print(f"Loaded {len(chunks)} chunks ({data_block_count} data blocks) in {time.time()-start_time:.2f}s")
        print("Data blocks are numbered 0 to", data_block_count - 1)
        print("Starting playback...")

        play_audio(chunks, args.control)
    except Exception as e:
        print(f"Error: {e}")
