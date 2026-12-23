"""acornassets.py - downloads game information and pictures for Acorn Game Loader.

For the BBC Model B and BBC Master, details and a screenshot come first from the
Complete BBC Micro Games Archive (bbcmicro.co.uk): year, publisher, author, genre,
players, joystick, save, which BBC models it runs on, and its notes. Only the
game's page and screenshot are read; game files are never downloaded.

Wikipedia adds a description where the game has its own article (and the
details, for the Electron), and its List of Acorn Electron games gives a year and
publisher for many more.

Info files and pictures that already exist are never replaced, so anything added
by hand stays. A game whose info has empty details (year, publisher, developer,
genre or players) has just those filled in, and on the BBC systems a game with no
picture is looked up for one. On the Electron only the genre, author and players
are taken from the BBC archive, as the year and publisher can differ.

    acornassets.py --jobs jobs.txt --system ModelB --info-root ModelB\\Info
                   --image-root ModelB\\Images --cache ModelB\\Settings

jobs.txt holds one game file name (without .uef) per line. Progress is printed as
"Progress: n/total name", each find as "Found: name", and at the end
"Summary: found n, year and publisher only n, not found n". A problem that stops
the run is printed as "Error: message".
"""
import argparse
import difflib
import html
import json
import os
import re
import sys
import time
import unicodedata
import urllib.error
import urllib.parse
import urllib.request

USER_AGENT = 'AcornGameLoader/1.3 (https://github.com/Nyimski/acorn-game-loader)'
TIMEOUT = 30
PAUSE = 0.5                 # seconds between games, to be polite to the sites
LIST_CACHE_DAYS = 7

WIKI_API = 'https://en.wikipedia.org/w/api.php'
BBC_SITE = 'https://bbcmicro.co.uk/'
IMAGE_EXTENSIONS = ('.png', '.jpg', '.jpeg', '.gif', '.bmp')
CATEGORY = 'Category:BBC Micro and Acorn Electron games'
ELECTRON_LIST = 'List of Acorn Electron games'

SYSTEMS = {
    'Atom': {'name': 'Acorn Atom', 'search': 'Acorn Atom'},
    'Electron': {'name': 'Acorn Electron', 'search': 'Acorn Electron'},
    'ModelB': {'name': 'BBC Model B', 'search': 'BBC Micro'},
    'Master': {'name': 'BBC Master', 'search': 'BBC Micro'},
}

ROMAN = {'ii': '2', 'iii': '3', 'iv': '4', 'v': '5', 'vi': '6'}
ARTICLES = {'the', 'a', 'an'}
# Words some collections add to say which machine a file is for (only at the ends)
MACHINE_WORDS = {'bbc', 'beeb', 'electron', 'elk', 'master128', 'm128', 'bbcb', 'bbcmicro'}
SMALL_WORDS = {'a', 'an', 'and', 'the', 'of', 'at', 'in', 'on', 'to', 'for', 'or', 'by',
               'vs', 'with', 'from', 'into', 'but', 'nor', 'as', 'de'}


# --- Names -----------------------------------------------------------------
def base_title(name):
    """The title part of a file name, without years, publishers or flags in brackets."""
    return re.split(r'\s*[(\[]', name, maxsplit=1)[0].strip()


def drop_machine_words(words):
    words = list(words)
    while len(words) > 1:
        if words[-1].lower() in MACHINE_WORDS:
            words.pop()
        elif words[0].lower() in MACHINE_WORDS:
            words.pop(0)
        else:
            break
    return words


def tidy_title(name):
    """'chuckie_egg_bbc' becomes 'Chuckie Egg'. Names without underscores that are
    not all lower case are left as they are, apart from a machine name."""
    title = base_title(name)
    if '_' in title or (title == title.lower() and re.search('[a-z]', title)):
        words = drop_machine_words(re.sub(r'\s+', ' ', title.replace('_', ' ')).strip().split(' '))
        out = []
        for index, word in enumerate(words):
            lower = word.lower()
            starts_part = index == 0 or out[-1] == '-' or out[-1].endswith(':')
            if lower in SMALL_WORDS and not starts_part:
                out.append(lower)
            elif lower in ('ii', 'iii', 'iv') or re.fullmatch(r'\d+d', lower):
                out.append(word.upper())
            else:
                out.append(word[:1].upper() + word[1:])
        title = ' '.join(out)
    else:
        title = ' '.join(drop_machine_words(title.split(' ')))
    return title.strip() or name


def plain_letters(text):
    return ''.join(c for c in unicodedata.normalize('NFKD', text) if not unicodedata.combining(c))


def name_key(title):
    title = plain_letters(title).lower().replace('&', ' and ')
    title = re.sub(r',\s*(the|a|an)$', '', title)
    words = re.findall(r'[a-z0-9]+', title)
    words = drop_machine_words(ROMAN.get(word, word) for word in words)
    while words and words[0] in ARTICLES and len(words) > 1:
        words = words[1:]
    return ''.join(words)


def name_keys(title):
    """Full title key, and the key of the part before any subtitle."""
    keys = [name_key(title)]
    for separator in (' - ', ': '):
        if separator in title:
            keys.append(name_key(title.split(separator)[0]))
    return [key for key in keys if key]


def article_key(title):
    """An article's key without a bracketed note such as '(video game)'."""
    return name_key(re.sub(r'\s*\([^)]*\)$', '', title))


# --- Web -------------------------------------------------------------------
def fetch(url):
    request = urllib.request.Request(url, headers={'User-Agent': USER_AGENT})
    for attempt in range(3):
        try:
            with urllib.request.urlopen(request, timeout=TIMEOUT) as response:
                return response.read().decode('utf-8', errors='replace')
        except urllib.error.HTTPError as error:
            if error.code in (429, 503) and attempt < 2:
                wait = error.headers.get('Retry-After', '')
                time.sleep(int(wait) if wait.isdigit() else 5 * (attempt + 1))
                continue
            raise
        except urllib.error.URLError:
            if attempt < 2:
                time.sleep(3)
                continue
            raise
    return ''


def fetch_bytes(url):
    request = urllib.request.Request(url, headers={'User-Agent': USER_AGENT})
    with urllib.request.urlopen(request, timeout=TIMEOUT) as response:
        return response.read()


def fetch_json(parameters):
    return json.loads(fetch(WIKI_API + '?' + urllib.parse.urlencode(parameters)))


# --- Wikitext --------------------------------------------------------------
def clean_wikitext(text):
    text = re.sub(r'<ref[^>]*/>', '', text)
    text = re.sub(r'<ref[^>]*>.*?</ref>', '', text, flags=re.S)
    text = re.sub(r'<!--.*?-->', '', text, flags=re.S)
    text = re.sub(r'<br\s*/?>', ', ', text)
    text = re.sub(r'\[\[(?:[^|\]]*\|)?([^\]]*)\]\]', r'\1', text)
    text = re.sub(r'\{\{\s*(?:vgrelease|video game release|vgrtbl|start date|release date|film date|dts|date)\s*\|([^{}]*)\}\}',
                  lambda m: ' '.join(p.strip() for p in m.group(1).split('|') if '=' not in p),
                  text, flags=re.I)
    # Sort keys: {{sort|key|shown}} keeps what is shown
    text = re.sub(r'\{\{\s*(?:sort|sortname)\s*\|([^{}]*)\}\}',
                  lambda m: m.group(1).split('|')[-1].strip(), text, flags=re.I)
    for _ in range(3):
        text = re.sub(r'\{\{\s*(?:ubl|unbulleted list|plainlist|flatlist|hlist|collapsible list)\s*\|([^{}]*)\}\}',
                      lambda m: ', '.join(p.strip() for p in m.group(1).split('|') if '=' not in p),
                      text, flags=re.I)
        text = re.sub(r'\{\{[^{}]*\}\}', ' ', text)
    text = re.sub(r"'{2,}", '', text)
    text = re.sub(r'<[^>]+>', '', text)
    text = re.sub(r'^\s*[*#]\s*', '', text, flags=re.M)
    text = re.sub(r'\s*\n\s*', ', ', text.strip())
    text = re.sub(r'(,\s*)+', ', ', text)
    return re.sub(r'\s+', ' ', text).strip(' ,')


def infobox_fields(wikitext):
    fields, depth, current, buffer = {}, 0, None, []
    start = re.search(r'\{\{\s*Infobox', wikitext, re.I)
    if not start:
        return fields
    index = start.end()
    while index < len(wikitext):
        pair = wikitext[index:index + 2]
        if pair in ('{{', '[['):
            depth += 1
            buffer.append(pair)
            index += 2
            continue
        if pair in ('}}', ']]'):
            if depth == 0 and pair == '}}':
                break
            depth -= 1
            buffer.append(pair)
            index += 2
            continue
        if wikitext[index] == '|' and depth == 0:
            if current:
                fields[current] = ''.join(buffer)
            match = re.match(r'\|\s*([\w ]+?)\s*=', wikitext[index:])
            current = match.group(1).lower() if match else None
            buffer = []
            index += match.end() if match else 1
            continue
        buffer.append(wikitext[index])
        index += 1
    if current:
        fields[current] = ''.join(buffer)
    return fields


def split_outside_links(text, separator):
    """Splits on a separator that is not inside [[...]] or {{...}}."""
    parts, depth, start, index = [], 0, 0, 0
    while index < len(text):
        pair = text[index:index + 2]
        if pair in ('[[', '{{'):
            depth += 1
            index += 2
        elif pair in (']]', '}}'):
            depth = max(0, depth - 1)
            index += 2
        elif depth == 0 and text.startswith(separator, index) and \
                (separator == '||' or not text.startswith('||', index) and not text[index - 1:index] == '|'):
            parts.append(text[start:index])
            index += len(separator)
            start = index
        else:
            index += 1
    parts.append(text[start:])
    return parts


def table_rows(wikitext):
    """Each row of every table in the wikitext, as a list of cleaned cell texts."""
    rows = []
    for table in re.findall(r'\{\|.*?\n\|\}', wikitext, flags=re.S):
        for chunk in re.split(r'\n\|-[^\n]*', table)[1:]:
            cells = []
            for line in chunk.split('\n'):
                line = line.strip()
                if not line.startswith('|') or line.startswith(('|}', '|+')):
                    continue
                for cell in split_outside_links(line[1:], '||'):
                    # "style=... | text": the text is after the attributes' bar
                    cells.append(clean_wikitext(split_outside_links(cell, '|')[-1]))
            if cells:
                rows.append(cells)
    return rows


# --- Wikipedia articles ----------------------------------------------------
def find_article(title, system):
    keys = name_keys(title)
    results = fetch_json({
        'action': 'query', 'list': 'search', 'format': 'json', 'srlimit': 10,
        'srsearch': f'{title} video game {SYSTEMS[system]["search"]}'})['query']['search']
    candidates = [r['title'] for r in results
                  if article_key(r['title']) in keys or
                  difflib.SequenceMatcher(None, article_key(r['title']), keys[0]).ratio() >= 0.9]
    if not candidates:
        return None
    # Only an article in the BBC Micro and Electron games category is taken, so a
    # game of the same name on another machine is never used
    found = fetch_json({
        'action': 'query', 'format': 'json', 'prop': 'categories', 'redirects': 1,
        'titles': '|'.join(candidates[:20]), 'clcategories': CATEGORY, 'cllimit': 50})['query']
    tagged = {page['title'] for page in found.get('pages', {}).values() if page.get('categories')}
    redirect = {r['from']: r['to'] for r in found.get('redirects', [])}
    for candidate in candidates:
        if redirect.get(candidate, candidate) in tagged:
            return redirect.get(candidate, candidate)
    return None


def article_info(title, system):
    article = find_article(title, system)
    if not article:
        return None
    pages = fetch_json({
        'action': 'query', 'format': 'json', 'redirects': 1, 'titles': article,
        'prop': 'extracts|revisions', 'exintro': 1, 'explaintext': 1,
        'rvprop': 'content', 'rvslots': 'main', 'rvsection': 0})['query']['pages']
    page = next(iter(pages.values()))
    wikitext = page.get('revisions', [{}])[0].get('slots', {}).get('main', {}).get('*', '')
    fields = infobox_fields(wikitext)

    def field(*names):
        for name in names:
            value = clean_wikitext(fields.get(name, ''))
            if value:
                return value
        return ''

    years = re.findall(r'\b(19[789]\d|20[0-2]\d)\b', field('released', 'release'))
    return {
        'Publisher': field('publisher', 'publishers'),
        'Developer': field('developer', 'developers'),
        'Year': min(years) if years else '',
        'Genre': field('genre', 'genres'),
        'Players': field('modes', 'mode'),
        'About': re.sub(r'\n{2,}', '\n\n', page.get('extract', '').strip()),
        'Source': 'Wikipedia, https://en.wikipedia.org/wiki/' + urllib.parse.quote(page['title'].replace(' ', '_'))
                  + ' (text under CC BY-SA 4.0)',
    }


# --- Wikipedia's List of Acorn Electron games --------------------------------
def electron_list(cache_folder):
    """{name key: (year, publisher, compatibility)} from the list article, kept a week."""
    cache = os.path.join(cache_folder, 'wikipedia_electron_list.json')
    if os.path.exists(cache) and time.time() - os.path.getmtime(cache) < LIST_CACHE_DAYS * 86400:
        try:
            with open(cache, encoding='utf-8') as source:
                return {key: tuple(value) for key, value in json.load(source).items()}
        except (OSError, ValueError):
            pass
    pages = fetch_json({
        'action': 'query', 'format': 'json', 'redirects': 1, 'titles': ELECTRON_LIST,
        'prop': 'revisions', 'rvprop': 'content', 'rvslots': 'main'})['query']['pages']
    wikitext = next(iter(pages.values())).get('revisions', [{}])[0].get('slots', {}).get('main', {}).get('*', '')
    games = {}
    for cells in table_rows(wikitext):
        if len(cells) < 3 or not cells[0] or cells[0].lower() == 'name':
            continue
        years = re.findall(r'\b(19[789]\d|20[0-2]\d)\b', cells[1])
        entry = (years[0] if years else '', cells[2], cells[3] if len(cells) > 3 else '')
        for key in name_keys(re.sub(r'\s*\([^)]*\)$', '', cells[0])):
            games.setdefault(key, entry)
    try:
        os.makedirs(cache_folder, exist_ok=True)
        with open(cache, 'w', encoding='utf-8') as output:
            json.dump(games, output)
    except OSError:
        pass
    return games


# --- The Complete BBC Micro Games Archive -----------------------------------------
def html_text(fragment):
    """Text of an HTML fragment: line breaks become ", ", tags go, entities are read."""
    fragment = re.sub(r'<br\s*/?>', ', ', fragment, flags=re.I)
    fragment = re.sub(r'<[^>]+>', '', fragment)
    fragment = html.unescape(fragment).replace('\xa0', ' ')
    return re.sub(r'(,\s*)+', ', ', re.sub(r'\s+', ' ', fragment)).strip(' ,')


def bbc_compatibility(text):
    """'A:✘ B:✔ Master: Untested' becomes 'Model A: No, Model B: Yes, Master: Untested'."""
    parts = []
    for model, mark in re.findall(r'(B\+|A|B|Master|Electron)\s*:\s*(\S+)', text):
        mark = mark.strip()
        answer = {'\u2714': 'Yes', '\u2718': 'No'}.get(mark[:1], mark)
        parts.append(f'{"Model " + model if model in ("A", "B", "B+") else model}: {answer}')
    return ', '.join(parts) or text


def bbc_page_details(page, page_url=''):
    """The Details table, notes and screenshot from a bbcmicro.co.uk game page."""
    rows = {}
    for heading, value in re.findall(r'<tr>\s*<th>(.*?)</th>\s*<td>(.*?)</td>\s*</tr>', page, flags=re.S | re.I):
        rows.setdefault(html_text(heading).lower(), html_text(value))
    if not rows.get('title'):
        return None
    notes = ''
    match = re.search(r'<h2>\s*Notes\s*</h2>(.*?)</div>', page, flags=re.S | re.I)
    if match:
        paragraphs = [html_text(p) for p in re.split(r'</p>|<p[^>]*>', match.group(1), flags=re.I)]
        # A line that only pointed to a link, such as "More details at Stardot.", means nothing without it
        paragraphs = [p for p in paragraphs if p and not re.fullmatch(r'(More|Further) (details|information|info)\b.*\bat \w+\.?', p, flags=re.I)]
        notes = '\n\n'.join(paragraphs)
    shot = re.search(r'<meta property="og:image"\s+content="([^"]+)"', page) or \
        re.search(r'<h2>\s*Screenshot\s*</h2>\s*<p>\s*<img src="([^"]+)"', page, flags=re.I)
    own_url = re.search(r'<meta property="og:url"\s+content="([^"]+)"', page)
    url = html.unescape(own_url.group(1)) if own_url else page_url
    url = re.sub(r'&h=h$', '', url)
    genres = [rows.get('primary genre', ''), rows.get('secondary genre', '')]
    years = re.findall(r'\b(19[789]\d|20\d\d)\b', rows.get('year', ''))
    return {
        'Title': rows['title'],
        'Year': years[0] if years else '',
        'Publisher': rows.get('publisher') or rows.get('publishers', ''),
        'Developer': rows.get('author') or rows.get('authors', ''),
        'Genre': ', '.join(g for g in genres if g),
        'Players': rows.get('players', ''),
        'Joystick': rows.get('joystick', ''),
        'Save': rows.get('save', ''),
        'Compatibility': bbc_compatibility(rows.get('compatibility', '')),
        'Notes': notes,
        'Screenshot': urllib.parse.urljoin(BBC_SITE, html.unescape(shot.group(1))) if shot else '',
        'Source': f'Complete BBC Micro Games Archive, {url}' if url else 'Complete BBC Micro Games Archive',
    }


def bbc_search_results(page):
    """(game id, title) for each game linked from a bbcmicro.co.uk results page."""
    found = []
    for link in re.finditer(r'<a\b[^>]*href="(?:https?://(?:www\.)?bbcmicro\.co\.uk/)?game\.php\?id=(\d+)[^"]*"[^>]*>(.*?)</a>',
                            page, flags=re.S | re.I):
        game_id, inside = link.group(1), link.group(2)
        title = html_text(inside)
        if not title:   # a picture link: use its alt or title text
            alt = re.search(r'\b(?:alt|title)="([^"]+)"', inside + link.group(0))
            title = html.unescape(alt.group(1)) if alt else ''
        if title:
            found.append((game_id, title))
    return found


def bbc_info(title):
    """Searches the archive by title and reads the best-matching game's page."""
    keys = name_keys(title)
    page = fetch(BBC_SITE + 'index.php?' + urllib.parse.urlencode({'search': title, 'on_T': 'on'}))
    best = None
    for game_id, found_title in bbc_search_results(page):
        found_keys = name_keys(re.sub(r'\s*\((?:AKA|aka)[^)]*\)', '', found_title))
        if any(key in keys for key in found_keys):
            best = game_id
            break
        if best is None and difflib.SequenceMatcher(None, found_keys[0] if found_keys else '', keys[0]).ratio() >= 0.9:
            best = game_id
    if best is None:
        return None
    page_url = f'{BBC_SITE}game.php?id={best}'
    return bbc_page_details(fetch(page_url), page_url)


def save_screenshot(url, image_root, game):
    if not url or not image_root:
        return False
    ext = os.path.splitext(urllib.parse.urlparse(url).path)[1].lower()
    if ext not in IMAGE_EXTENSIONS:
        ext = '.png'
    data = fetch_bytes(url)
    if len(data) < 64:
        return False
    os.makedirs(image_root, exist_ok=True)
    with open(os.path.join(image_root, game + ext), 'wb') as output:
        output.write(data)
    return True


def has_picture(image_root, game):
    return bool(image_root) and any(os.path.exists(os.path.join(image_root, game + ext)) for ext in IMAGE_EXTENSIONS)


def write_info(path, title, system, info):
    lines = [
        f'Title: {title}',
        f'System: {SYSTEMS[system]["name"]}',
        f'Publisher: {info.get("Publisher", "")}',
        f'Developer: {info.get("Developer", "")}',
        f'Year: {info.get("Year", "")}',
        f'Genre: {info.get("Genre", "")}',
        f'Players: {info.get("Players", "")}',
    ] + [f'{field}: {info[field]}' for field in ('Joystick', 'Save', 'Compatibility') if info.get(field)] + [
        '',
        'About:',
        info.get('About') or 'No description found yet. Add your own notes here in Edit Mode.',
    ]
    sources = info.get('Sources') or ([info['Source']] if info.get('Source') else [])
    if sources:
        lines += [''] + [f'Source: {source}' for source in sources]
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, 'w', encoding='utf-8') as output:
        output.write('\r\n'.join(line.rstrip() for line in lines) + '\r\n')


FILL_FIELDS = ('Year', 'Publisher', 'Developer', 'Genre', 'Players')
# On the Electron, only what is the same for both versions of a game is taken from
# the BBC archive: the year, publisher, compatibility and screenshot can differ
ELECTRON_FROM_BBC = ('Developer', 'Genre', 'Players')


def detail_block(lines):
    """(first, end) of the detail lines at the top of an info file: up to About:,
    or else the first run of "Name: value" lines."""
    for index, line in enumerate(lines):
        if line.lower().startswith('about:'):
            return 0, index
    end = 0
    while end < len(lines) and re.match(r'^\s*[A-Za-z][A-Za-z ]{0,24}:', lines[end]):
        end += 1
    return 0, end


def read_details(path):
    with open(path, encoding='utf-8-sig', errors='replace') as source:
        lines = source.read().splitlines()
    details = {}
    first, end = detail_block(lines)
    for line in lines[first:end]:
        if ':' in line:
            name, value = line.split(':', 1)
            details.setdefault(name.strip().lower(), value.strip())
    return details


def fill_info(path, values, sources):
    """Fills the given fields where the file has them empty or missing; nothing that
    has a value is changed. Adds Source lines it does not have yet."""
    with open(path, encoding='utf-8-sig', errors='replace') as source:
        lines = source.read().splitlines()
    first, end = detail_block(lines)
    for field, value in values.items():
        where = next((i for i in range(first, end)
                      if lines[i].split(':', 1)[0].strip().lower() == field.lower()), None)
        if where is None:
            last = max((i for i in range(first, end) if ':' in lines[i]), default=end - 1)
            lines.insert(last + 1, f'{field}: {value}')
            end += 1
        elif lines[where].split(':', 1)[1].strip() == '':
            lines[where] = f'{field}: {value}'
    for source_line in sources:
        if not any(source_line in line for line in lines):
            if lines and lines[-1].strip() and not lines[-1].startswith('Source:'):
                lines.append('')
            lines.append(f'Source: {source_line}')
    with open(path, 'w', encoding='utf-8') as output:
        output.write('\r\n'.join(lines) + '\r\n')


def main():
    parser = argparse.ArgumentParser(description='Game info for Acorn Game Loader')
    parser.add_argument('--jobs', required=True)
    parser.add_argument('--system', required=True, choices=sorted(SYSTEMS))
    parser.add_argument('--info-root', required=True)
    parser.add_argument('--cache', required=True)
    parser.add_argument('--image-root', default='', help='where to save screenshots (BBC systems)')
    args = parser.parse_args()
    try:
        sys.stdout.reconfigure(encoding='utf-8', line_buffering=True)
    except AttributeError:
        pass

    with open(args.jobs, encoding='utf-8-sig') as source:
        games = [line.strip() for line in source if line.strip()]
    counts = {'found': 0, 'listed': 0, 'filled': 0, 'missing': 0, 'pictures': 0}

    try:
        listed = electron_list(args.cache)
    except Exception as error:      # the list only fills gaps, so carry on without it
        print(f'Note: could not read the Electron games list ({error})', flush=True)
        listed = {}

    bbc_system = args.system in ('ModelB', 'Master')
    try:
        for number, game in enumerate(games, 1):
            print(f'Progress: {number}/{len(games)} {game}', flush=True)
            target = os.path.join(args.info_root, game + '.txt')
            have_info = os.path.exists(target)
            existing = read_details(target) if have_info else {}
            empty_fields = [f for f in FILL_FIELDS if not existing.get(f.lower())] if have_info else []
            need_picture = bbc_system and bool(args.image_root) and not has_picture(args.image_root, game)
            if have_info and not empty_fields and not need_picture:
                continue
            title = tidy_title(game)

            # The BBC archive: everything on the BBC systems; on the Electron only
            # genre, author and players, and only when one of those is wanted
            bbc = None
            wanted_from_bbc = not have_info or need_picture or any(f in ELECTRON_FROM_BBC for f in empty_fields)
            if bbc_system or wanted_from_bbc:
                try:
                    bbc = bbc_info(title)
                except (urllib.error.URLError, OSError) as problem:
                    # The archive being unreachable does not stop the Wikipedia part
                    print(f'Note: the BBC archive did not answer for {game} ({problem})', flush=True)
            if bbc and not bbc_system:
                bbc = {field: bbc[field] for field in ELECTRON_FROM_BBC if bbc.get(field)} | \
                      {'Source': bbc['Source'] + ' (genre and author from the BBC version)'}

            got_picture = False
            if need_picture and bbc and bbc.get('Screenshot'):
                try:
                    got_picture = save_screenshot(bbc['Screenshot'], args.image_root, game)
                except urllib.error.HTTPError:
                    got_picture = False
                if got_picture:
                    counts['pictures'] += 1

            wiki = article_info(title, args.system) if (not have_info or empty_fields) else None
            row = next((listed[key] for key in name_keys(title) if key in listed), None)

            used_list = []

            def best(field):
                for found in (bbc, wiki):
                    if found and found.get(field):
                        return found[field]
                if row and field in ('Year', 'Publisher') and row[0 if field == 'Year' else 1]:
                    used_list.append(field)
                    return row[0 if field == 'Year' else 1]
                return ''

            def sources_used():
                used = [found['Source'] for found in (bbc, wiki) if found and found.get('Source')]
                if used_list:
                    used.append('Wikipedia, https://en.wikipedia.org/wiki/List_of_Acorn_Electron_games')
                return used

            if not have_info:
                info = {field: best(field) for field in FILL_FIELDS + ('Joystick', 'Save', 'Compatibility')}
                if row and not bbc_system and not info['Compatibility']:
                    info['Compatibility'] = row[2]
                about = [wiki.get('About', '')] if wiki else []
                if bbc_system and bbc and bbc.get('Notes'):
                    about.append(bbc['Notes'])
                info['About'] = '\n\n'.join(a for a in about if a)
                info['Sources'] = sources_used()
                if any(info[field] for field in FILL_FIELDS):
                    counts['found' if (bbc or wiki) else 'listed'] += 1
                    write_info(target, bbc.get('Title', title) if bbc else title, args.system, info)
                    print(f'Found: {game}', flush=True)
                elif not got_picture:
                    counts['missing'] += 1
            else:
                values = {field: best(field) for field in empty_fields}
                values = {field: value for field, value in values.items() if value}
                if values:
                    fill_info(target, values, sources_used())
                    counts['filled'] += 1
                    print(f'Found: {game}', flush=True)
                elif got_picture:
                    print(f'Found: {game}', flush=True)
                else:
                    counts['missing'] += 1
            time.sleep(PAUSE)
    except (urllib.error.URLError, OSError, ValueError, KeyError) as error:
        print(f'Error: {error}', flush=True)
        return 1

    print(f'Summary: new info for {counts["found"] + counts["listed"]}, gaps filled for {counts["filled"]}, '
          f'pictures {counts["pictures"]}, nothing found for {counts["missing"]}', flush=True)
    return 0


if __name__ == '__main__':
    sys.exit(main())
