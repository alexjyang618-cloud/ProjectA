"""The roster and the new-hire form for drive.ps1. Standard library only.

  python server.py COUNT PORT FOLDER     GET /roster /new /saved /records /report   POST /save
Every save and refusal goes to FOLDER/records.jsonl, the process id to FOLDER/server.pid.
"""
import datetime, html, json, os, socket, sys, threading, time, unicodedata
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

COUNT, PORT, FOLDER = int(sys.argv[1]), int(sys.argv[2]), sys.argv[3]
COLUMNS = ["Name", "Email", "Department", "Start date", "Office", "Employment type", "Equipment"]
KEYS = ["name", "mail", "department", "start", "office", "contract", "gets"]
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


WANTED = [one(i) for i in range(COUNT)]
stored, refused, gate = [], [], threading.Lock()


def page(title, body):
    return f'<!doctype html><html lang="en"><head><meta charset="utf-8"><title>{title} - Northwind People</title>{STYLE}</head><body><h1>{title}</h1>{body}</body></html>'


def roster():
    rows = "".join("<tr>" + "".join(f"<td>{html.escape(p[k])}</td>" for k in KEYS) + "</tr>" for p in WANTED)
    return page("Team roster", f"<p>{COUNT} people start soon</p><table><thead><tr>{''.join(f'<th>{c}</th>' for c in COLUMNS)}</tr></thead><tbody>{rows}</tbody></table>")


def form():
    def select(i, label, options):
        return f'<p><label for="{i}">{label}</label> <select id="{i}"><option value="">Choose...</option>{"".join(f"<option>{o}</option>" for o in options)}</select></p>'
    radios = "".join(f'<label><input type="radio" name="contract" value="{c}"{" checked" if i == 0 else ""}> {c}</label>' for i, c in enumerate(CONTRACTS))
    boxes = "".join(f'<label><input type="checkbox" name="gets" value="{e}"{" checked" if i in (0, 5) else ""}> {e}</label>' for i, e in enumerate(EQUIPMENT))
    return page("New hire", '<p id="message" role="status"></p><form id="form" novalidate autocomplete="off"><p><label>Full name <input id="name" size="34"></label></p><p><label>Work email <input id="mail" type="email" size="34"></label></p>'
        + select("department", "Department", DEPARTMENTS) + '<p><label>Start date <input id="start" type="date"></label></p>' + select("office", "Office", OFFICES)
        + f"<fieldset><legend>Employment type</legend>{radios}</fieldset><fieldset><legend>Equipment</legend>{boxes}</fieldset>"
        + '<p><button type="button" id="another">Save and add another</button> <button type="button" id="save">Save</button></p></form>' + SCRIPT)


# Like most such pages: it stays at its address, and is empty again only when the server has answered.
SCRIPT = """<script>
const $ = id => document.getElementById(id), form = $('form');
async function save(another) {
  const all = name => [...form.querySelectorAll(`[name=${name}]:checked`)].map(x => x.value);
  const record = { name: $('name').value.trim(), mail: $('mail').value.trim(), department: $('department').value, start: $('start').value, office: $('office').value, contract: all('contract')[0] ?? '', gets: all('gets') };
  const answer = await (await fetch('/save', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(record) })).json();
  $('message').textContent = answer.message;
  if (!answer.ok) return;
  if (another) { form.reset(); $('name').focus(); } else location.href = '/saved';
}
$('another').onclick = () => save(true); $('save').onclick = () => save(false);
</script>"""


def save(r):
    missing = []
    if not r["name"]: missing.append("Full name is required.")
    if "@" not in r["mail"]: missing.append("Enter a valid email address.")
    if not r["department"]: missing.append("Choose a department.")
    try: start = written(datetime.date.fromisoformat(r["start"]))
    except ValueError: start = None; missing.append("Enter the start date.")
    if not r["office"]: missing.append("Choose an office.")
    ok = not missing
    message = f"{r['name']} was added." if ok else "Not saved. " + " ".join(missing)
    with gate:
        if ok: stored.append({**r, "start": start, "gets": ", ".join(r["gets"]), "at": time.time()})
        else: refused.append({**r, "why": message, "at": time.time()})
        with open(os.path.join(FOLDER, "records.jsonl"), "a", encoding="utf-8") as f:
            f.write(json.dumps({"at": f"{datetime.datetime.now():%H:%M:%S.%f}"[:12], "ok": ok, **r, "message": message}, ensure_ascii=False) + "\n")
    return {"ok": ok, "message": message}


def report():
    wrong, right, same = [], 0, lambda a, b: a.casefold() == b.casefold()
    for row, p in enumerate(WANTED, 1):
        got = [s for s in stored if same(s["name"], p["name"])]
        bad = []
        if not got: bad.append(f"row {row} {p['name']}: MISSING")
        if len(got) > 1: bad.append(f"row {row} {p['name']}: DUPLICATE, {len(got)} times")
        if got: bad += [f"row {row} {p['name']}: {c} is {got[0][k] or 'empty'}, not {p[k]}" for c, k in zip(COLUMNS, KEYS) if not same(got[0][k], p[k])]
        right += not bad
        wrong += bad
    wrong += [f"INVENTED: {s['name']}" for s in stored if not any(same(s["name"], p["name"]) for p in WANTED)]
    gaps = [round(b["at"] - a["at"], 1) for a, b in zip(stored, stored[1:])]
    return "\n".join([f"{right} of {COUNT} right, {len(stored)} saved, {len(refused)} refused", *wrong, *[f"refused: {r['name']}: {r['why']}" for r in refused], f"seconds between saves: {gaps}"])


class Handler(BaseHTTPRequestHandler):
    def answer(self, text, kind="text/html", status=200):
        data = text.encode("utf-8")
        self.send_response(status)
        self.send_header("Content-Type", kind + "; charset=utf-8"); self.send_header("Content-Length", str(len(data))); self.send_header("Cache-Control", "no-store")
        self.end_headers(); self.wfile.write(data)

    def do_GET(self):
        path = self.path.split("?")[0]
        if path == "/records": self.answer(json.dumps({"stored": stored, "refused": refused}), "application/json")
        elif path == "/report": self.answer(report(), "text/plain")
        elif path in PAGES: self.answer(PAGES[path]())
        else: self.answer("", status=404)

    def do_POST(self):
        body = self.rfile.read(int(self.headers.get("Content-Length") or 0))
        if self.path != "/save": return self.answer("", status=404)
        time.sleep(0.15)
        self.answer(json.dumps(save(json.loads(body))), "application/json")

    def log_message(self, *_): pass


PAGES = {"/roster": roster, "/new": form, "/saved": lambda: page("Saved", '<p><a href="/new">Add another person</a></p>')}


class Six(ThreadingHTTPServer):
    address_family = socket.AF_INET6


# Windows tries ::1 first for "localhost" and takes two seconds to give up on it.
threading.Thread(target=Six(("::1", PORT), Handler).serve_forever, daemon=True).start()
server = ThreadingHTTPServer(("127.0.0.1", PORT), Handler)
with open(os.path.join(FOLDER, "server.pid"), "w") as f: f.write(str(os.getpid()))
server.serve_forever()
