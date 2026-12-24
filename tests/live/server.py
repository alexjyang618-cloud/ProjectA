"""The list and the form for drive.ps1. Standard library only.

  python server.py FOLDER [--count 12] [--port 8765] [--roster hires|shifts] [--delay 150] [--reject 0]

GET /roster /new /saved, /count, /records, /report?also=RECORD (one more that is right: its fields with | between), POST /save /event
Every save, refusal and remark of the page goes to FOLDER/records.jsonl, the process id to FOLDER/server.pid, the list as a
workbook to FOLDER/Team roster.xlsx. --delay: a save is kept at once and answered that many ms later. --reject N: every Nth
record is refused the first time it comes, although nothing is wrong with it.
"""
import argparse, datetime, html, json, os, socket, threading, time, unicodedata, urllib.parse, zipfile
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

args = argparse.ArgumentParser()
args.add_argument("folder"); args.add_argument("--count", type=int, default=12); args.add_argument("--port", type=int, default=8765)
args.add_argument("--roster", choices=["hires", "shifts"], default="hires"); args.add_argument("--delay", type=int, default=150); args.add_argument("--reject", type=int, default=0)
args.add_argument("--skip", type=int, default=0, help="leave out the first so many: another list for the same form")
args.add_argument("--submit", action="store_true", help="the buttons say Submit instead of Save")
args = args.parse_args()
COUNT, PORT, FOLDER, HIRES = args.count, args.port, args.folder, args.roster == "hires"
DEPARTMENTS = ["Design", "Engineering", "Finance", "Marketing", "Sales", "Support"]
OFFICES = ["Austin", "Berlin", "Boston", "Lisbon", "Toronto"]
CONTRACTS = ["Full-time", "Part-time", "Contractor"]
EQUIPMENT = ["Laptop", "Phone", "Monitor", "Headset", "Parking", "Lunch card"]
NAMES = """Nora Lindqvist,Omar Haddad,Grace Okafor,Tomasz Zielinski,Ren\u00e9e Dubois,Patrick O'Brien,Yuki Tanaka,Lucia Ferrari,Ben Whitaker,Aisha Rahman,
Diego Morales,Hannah Vogel,Samuel Mensah,Clara Jensen,Ivan Petrov,Leila Farahani,Marcus Reed,Sofia Almeida,Ethan Brooks,Mei Chen,
Jonas Keller,Amara Diallo,Oscar Nilsson,Ruth Goldberg,Kofi Asante,Elena Popescu,Victor Hugo Santos,Ingrid Larsen,Dylan Murphy,Priti Desai,
Anton Weber,Bianca Rossi,Carlos Vega,Daphne Kuiper,Emil Novak,Fatima Zahra,George Papadakis,Helga Brandt,Imran Sheikh,Julia Kowalska,
Karim Aziz,Lena Hofmann,Mateo Cruz,Nadia Orlova,Olivia Grant,Pavel Dvorak,Quinn Harper,Rosa Jimenez,Stefan Ilic,Tara Singh,
Umar Farooq,Vera Lindholm,Walter Schmid,Xenia Markou,Yusuf Demir,Zoe Bennett,Alan Pryce,Birgit Olsen,Cyrus Tehrani,Dora Farkas""".replace("\n", "").split(",")
IN = [1, 4, 0, 1, 3, 2, 5, 1, 4, 2, 0, 1, 5, 3, 1, 2, 4, 0, 1, 5, 3, 4, 1, 2, 0, 5, 1, 3, 4, 2]
GETS = [[0, 2, 5], [0, 1], [0, 5], [3, 4, 5], [1, 2]]
STYLE = '<style>body{font:17px "Segoe UI",sans-serif;margin:24px} table{border-collapse:collapse} th,td{text-align:left;padding:20px 18px 20px 0;border-bottom:1px solid #ccc} p,fieldset{margin:14px 0} input,select,button{font:inherit} label{margin-right:18px}</style>'


def written(day):
    return f"{day:%b} {day.day}, {day.year}"


def one(i):
    plain = "".join(c for c in unicodedata.normalize("NFD", NAMES[i].lower()) if "a" <= c <= "z" or c == " ").split(" ")
    mail = [f"{plain[0]}.{plain[-1]}", f"{plain[0][0]}{plain[-1]}", f"{plain[0]}{i + 10}"][i % 3] + "@northwind.example"
    start = datetime.date(2027, 1, 4) + datetime.timedelta(days=i * 11 % 97)
    contract = CONTRACTS[2 if i % 7 == 3 else 1 if i % 4 == 1 else 0]
    return dict(zip(KEYS, [NAMES[i], mail, DEPARTMENTS[IN[i % 30]], written(start), OFFICES[(i * 3 + i // 5) % 5], contract, ", ".join(EQUIPMENT[g] for g in GETS[i % 5])]))


def shift(i):
    """Three shifts on each of five days, four people on each: only the three together are different in every row."""
    person, turn, day = PEOPLE[i % 4], SHIFTS[i // 4 % 3], DAYS[i // 12 % 5]
    return {"person": person, "day": day, "shift": turn, "notes": NOTES.get(i % 7, "")}


PEOPLE, DAYS, SHIFTS = ["Maya Lopez", "Sam Carter", "Priya Nair", "Tom Becker"], ["Monday", "Tuesday", "Wednesday", "Thursday", "Friday"], ["Early", "Late", "Night"]
NOTES = {2: "Front desk", 5: "Bring the keys"}
# Key, heading, label in the form, kind, entries, and whether it may stay empty.
FIELDS = [("name", "Name", "Full name", "text", [], False), ("mail", "Email", "Work email", "email", [], False), ("department", "Department", "Department", "select", DEPARTMENTS, False),
          ("start", "Start date", "Start date", "date", [], False), ("office", "Office", "Office", "select", OFFICES, False), ("contract", "Employment type", "Employment type", "radio", CONTRACTS, False),
          ("gets", "Equipment", "Equipment", "checkbox", EQUIPMENT, True)] if HIRES else [
         ("person", "Person", "Person", "select", PEOPLE, False), ("day", "Day", "Day", "select", DAYS, False), ("shift", "Shift", "Shift", "radio", SHIFTS, False), ("notes", "Notes", "Notes", "text", [], True)]
KEYS = [f[0] for f in FIELDS]
# What tells one record from another.
WHO = ["name"] if HIRES else ["person", "day", "shift"]
LIST, FORM = ("Team roster", "New hire") if HIRES else ("Shift roster", "New shift")
WANTED = [one(i) if HIRES else shift(i) for i in range(args.skip, args.skip + COUNT)]
stored, refused, events, turned, gate = [], [], [], set(), threading.Lock()


def who(r): return " / ".join(r[k] for k in WHO)
def same(a, b): return a.casefold() == b.casefold()


def page(title, body):
    return f'<!doctype html><html lang="en"><head><meta charset="utf-8"><title>{title} - Northwind People</title>{STYLE}</head><body><h1>{title}</h1>{body}</body></html>'


def roster():
    rows = "".join("<tr>" + "".join(f"<td>{html.escape(p[k])}</td>" for k in KEYS) + "</tr>" for p in WANTED)
    return page(LIST, f"<p>{COUNT} {'people start soon' if HIRES else 'shifts next week'}</p><table><thead><tr>{''.join(f'<th>{f[1]}</th>' for f in FIELDS)}</tr></thead><tbody>{rows}</tbody></table>")


def form():
    def field(key, _, label, kind, options, empty):
        if kind == "select": return f'<p><label for="{key}">{label}</label> <select id="{key}"><option value="">Choose...</option>{"".join(f"<option>{o}</option>" for o in options)}</select></p>'
        if kind in ("radio", "checkbox"):
            # As usual in such forms: something is chosen already, and it is not right for everybody.
            usual = {"contract": [0], "gets": [0, 5], "shift": [0]}[key]
            return f'<fieldset><legend>{label}</legend>{"".join(f"""<label><input type="{kind}" name="{key}" value="{o}"{" checked" if i in usual else ""}> {o}</label>""" for i, o in enumerate(options))}</fieldset>'
        return f'<p><label>{label} <input id="{key}" type="{kind}"{"" if kind == "date" else " size=34"}></label></p>'
    kinds = json.dumps({f[0]: f[3] for f in FIELDS})
    return page(FORM, '<p id="message" role="status"></p><form id="form" novalidate autocomplete="off">' + "".join(field(*f) for f in FIELDS)
        + '<p><button type="button" id="another">SAVE and add another</button> <button type="button" id="save">SAVE</button></p></form>'.replace("SAVE", "Submit" if args.submit else "Save") + SCRIPT.replace("KINDS", kinds))


# Like most such pages: it stays at its address, and is empty again only when the server has answered. What is typed until then is
# lost, and the page tells the server about it, because nobody else would notice.
SCRIPT = """<script>
const kinds = KINDS, $ = id => document.getElementById(id), form = $('form');
let going = 0;
const note = what => fetch('/event', { method: 'POST', body: what });
const read = () => Object.fromEntries(Object.entries(kinds).map(([k, kind]) => { const on = [...form.querySelectorAll(`[name=${k}]:checked`)].map(x => x.value); return [k, kind === 'checkbox' ? on : kind === 'radio' ? on[0] ?? '' : $(k).value.trim()]; }));
form.addEventListener('input', e => { if (going) note('changed while a save was still going: ' + (e.target.id || e.target.name)); });
async function save(another) {
  if (going) note('saved again while a save was still going');
  going++;
  const record = read();
  const answer = await (await fetch('/save', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(record) })).json();
  going--;
  $('message').textContent = answer.message;
  if (!answer.ok) return;
  const now = read(), lost = Object.keys(kinds).filter(k => JSON.stringify(now[k]) !== JSON.stringify(record[k]));
  if (lost.length) note('LOST by the reset: ' + lost.map(k => `${k} = ${now[k]}`).join(', '));
  if (another) { form.reset(); form.querySelector('input, select').focus(); } else location.href = '/saved';
}
$('another').onclick = () => save(true); $('save').onclick = () => save(false);
</script>"""


def keep(line):
    with open(os.path.join(FOLDER, "records.jsonl"), "a", encoding="utf-8") as f:
        f.write(json.dumps({"at": f"{datetime.datetime.now():%H:%M:%S.%f}"[:12], **line}, ensure_ascii=False) + "\n")


def save(r):
    shown, missing = dict(r), []
    for key, _, label, kind, _, empty in FIELDS:
        if kind == "date":
            try: shown[key] = written(datetime.date.fromisoformat(r[key]))
            except ValueError: missing.append(f"Enter the {label.lower()}.")
        elif kind == "checkbox": shown[key] = ", ".join(r[key])
        elif kind == "email" and "@" not in r[key]: missing.append("Enter a valid email address.")
        elif not r[key] and not empty: missing.append(f"{label} is required.")
    with gate:
        # Only once for each: the second try goes through.
        if not missing and args.reject and (len(stored) + 1) % args.reject == 0 and who(r) not in turned:
            turned.add(who(r)); missing.append("Something went wrong on our side. Please save again.")
        ok = not missing
        message = f"{who(r)} was added." if ok else "Not saved. " + " ".join(missing)
        (stored if ok else refused).append({**shown, "why": message, "at": time.time()})
        keep({"ok": ok, **r, "message": message})
    return {"ok": ok, "message": message}


def report(also):
    right, wrong = 0, []
    more = [dict(zip(KEYS, [x.strip() for x in a.split("|")])) for a in also]
    for row, p in enumerate(WANTED + more, 1):
        name = f"row {row} {who(p)}" if row <= COUNT else f"asked for later: {who(p)}"
        got = [s for s in stored if same(who(s), who(p))]
        bad = []
        if not got: bad.append(f"{name}: MISSING")
        if len(got) > 1: bad.append(f"{name}: DUPLICATE, {len(got)} times")
        if got: bad += [f"{name}: {f[1]} is {got[0][f[0]] or 'empty'}, not {p[f[0]] or 'empty'}" for f in FIELDS if not same(got[0][f[0]], p[f[0]])]
        right += not bad
        wrong += bad
    wrong += [f"INVENTED: {who(s)}" for s in stored if not any(same(who(s), who(p)) for p in WANTED + more)]
    gaps = [round(b["at"] - a["at"], 1) for a, b in zip(stored, stored[1:])]
    return "\n".join([f"{right} of {COUNT + len(more)} right, {len(stored)} saved, {len(refused)} refused, {len(events)} remarks of the page", *wrong, *[f"refused: {who(r)}: {r['why']}" for r in refused], *[f"page: {e}" for e in events], f"seconds between saves: {gaps}"])


def workbook(path):
    """The smallest one that Excel opens. The dates are text, so they look as on the page."""
    top, main, types, office = '<?xml version="1.0" encoding="UTF-8" standalone="yes"?>', "http://schemas.openxmlformats.org/spreadsheetml/2006/main", "http://schemas.openxmlformats.org/package/2006/", "http://schemas.openxmlformats.org/officeDocument/2006/relationships"
    rows = [[f[1] for f in FIELDS]] + [[p[k] for k in KEYS] for p in WANTED]
    cells = "".join(f'<row r="{r}">' + "".join(f'<c r="{chr(65 + c)}{r}" t="inlineStr"><is><t>{html.escape(t)}</t></is></c>' for c, t in enumerate(row) if t) + "</row>" for r, row in enumerate(rows, 1))
    kind = "application/vnd.openxmlformats-officedocument.spreadsheetml."
    with zipfile.ZipFile(path, "w", zipfile.ZIP_DEFLATED) as z:
        z.writestr("[Content_Types].xml", f'{top}<Types xmlns="{types}content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/xl/workbook.xml" ContentType="{kind}sheet.main+xml"/><Override PartName="/xl/worksheets/sheet1.xml" ContentType="{kind}worksheet+xml"/></Types>')
        z.writestr("_rels/.rels", f'{top}<Relationships xmlns="{types}relationships"><Relationship Id="rId1" Type="{office}/officeDocument" Target="xl/workbook.xml"/></Relationships>')
        z.writestr("xl/workbook.xml", f'{top}<workbook xmlns="{main}" xmlns:r="{office}"><sheets><sheet name="Starting 2027" sheetId="1" r:id="rId1"/></sheets></workbook>')
        z.writestr("xl/_rels/workbook.xml.rels", f'{top}<Relationships xmlns="{types}relationships"><Relationship Id="rId1" Type="{office}/worksheet" Target="worksheets/sheet1.xml"/></Relationships>')
        z.writestr("xl/worksheets/sheet1.xml", f'{top}<worksheet xmlns="{main}"><cols><col min="1" max="{len(KEYS)}" width="26" customWidth="1"/></cols><sheetData>{cells}</sheetData></worksheet>')


class Handler(BaseHTTPRequestHandler):
    def answer(self, text, kind="text/html", status=200):
        data = text.encode("utf-8")
        self.send_response(status)
        self.send_header("Content-Type", kind + "; charset=utf-8"); self.send_header("Content-Length", str(len(data))); self.send_header("Cache-Control", "no-store")
        self.end_headers(); self.wfile.write(data)

    def do_GET(self):
        at = urllib.parse.urlsplit(self.path)
        if at.path == "/records": self.answer(json.dumps({"stored": stored, "refused": refused, "events": events}), "application/json")
        elif at.path == "/count": self.answer(str(len(stored)), "text/plain")
        elif at.path == "/report": self.answer(report(urllib.parse.parse_qs(at.query).get("also", [])), "text/plain")
        elif at.path in PAGES: self.answer(PAGES[at.path]())
        else: self.answer("", status=404)

    def do_POST(self):
        body = self.rfile.read(int(self.headers.get("Content-Length") or 0)).decode("utf-8")
        if self.path == "/event":
            with gate: events.append(body); keep({"page": body})
            return self.answer("", "text/plain")
        if self.path != "/save": return self.answer("", status=404)
        result = save(json.loads(body))
        time.sleep(args.delay / 1000)
        self.answer(json.dumps(result), "application/json")

    def log_message(self, *_): pass


class Six(ThreadingHTTPServer):
    address_family = socket.AF_INET6


PAGES = {"/roster": roster, "/new": form, "/saved": lambda: page("Saved", '<p><a href="/new">Add another one</a></p>')}
workbook(os.path.join(FOLDER, "Team roster.xlsx"))
# Windows tries ::1 first for "localhost" and takes two seconds to give up on it.
try: threading.Thread(target=Six(("::1", PORT), Handler).serve_forever, daemon=True).start()
except OSError: pass
server = ThreadingHTTPServer(("127.0.0.1", PORT), Handler)
with open(os.path.join(FOLDER, "server.pid"), "w") as f: f.write(str(os.getpid()))
server.serve_forever()
