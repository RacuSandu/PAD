// Mod DEMO pentru GitHub Pages: pe Pages nu exista backend (doar fisiere statice),
// asa ca raspunsurile API-ului (/employees, /employee, /proxy/stats) sunt simulate in browser.
// Aceeasi pagina (index.html) ruleaza si pe SmartProxy real, unde acest fisier NU este inclus.
(function () {
  const db = [
    ["Ana Popescu", "Software Engineer", "IT", 2800], ["Ion Rusu", "Network Administrator", "IT", 2500],
    ["Maria Ceban", "Accountant", "Finance", 2200], ["Vasile Munteanu", "Project Manager", "IT", 3200],
    ["Elena Lungu", "QA Engineer", "IT", 2400], ["Petru Gutu", "DevOps Engineer", "IT", 3000],
    ["Irina Cojocaru", "HR Specialist", "HR", 2100], ["Andrei Botnaru", "Data Analyst", "Finance", 2700]
  ].map((r, i) => ({ id: i + 1, name: r[0], jobTitle: r[1], department: r[2], salary: r[3], updatedAt: new Date().toISOString() }));
  const nodes = ["dw1", "dw2", "dw3"]; let rr = 0, hits = 0, misses = 0; const seen = new Set();

  const json = (o, status, h) => new Response(JSON.stringify(o), { status: status || 200, headers: { "Content-Type": "application/json", ...h } });
  const esc = s => String(s).replace(/&/g, "&amp;").replace(/</g, "&lt;");
  const xml = e => `<employee><id>${e.id}</id><name>${esc(e.name)}</name><jobTitle>${esc(e.jobTitle)}</jobTitle><department>${esc(e.department)}</department><salary>${e.salary}</salary></employee>`;

  const realFetch = globalThis.fetch.bind(globalThis);
  globalThis.fetch = async function (input, init) {
    const url = new URL(typeof input === "string" ? input : input.url, "http://demo.local");
    const method = ((init && init.method) || "GET").toUpperCase();
    const p = url.pathname;
    if (!["/employees", "/employee", "/proxy/stats"].includes(p)) return realFetch(input, init);

    const node = nodes[rr++ % nodes.length];
    const key = method + url.search; let cache = "MISS";
    if (method === "GET") { if (seen.has(key)) { cache = "HIT"; hits++; } else { seen.add(key); misses++; } } else seen.clear();
    const h = { "X-Served-By": node, "X-Cache": cache };

    if (p === "/proxy/stats") return json({
      loadBalancer: { instances: nodes.map(n => ({ id: n, healthy: true, circuit: "closed", pendingWrites: 0, requests: rr })) },
      cache: { ttlSeconds: 30, hits, misses } });

    if (p === "/employees") {
      const off = +url.searchParams.get("offset") || 0, lim = +url.searchParams.get("limit") || 10, items = db.slice(off, off + lim);
      if (url.searchParams.get("format") === "xml")
        return new Response(`<employees><offset>${off}</offset><limit>${lim}</limit><total>${db.length}</total>${items.map(xml).join("")}</employees>`, { headers: { "Content-Type": "application/xml", ...h } });
      return json({ offset: off, limit: lim, total: db.length, items }, 200, h);
    }

    const body = init && init.body ? JSON.parse(init.body) : {};
    if (method === "PUT") {
      const i = db.findIndex(e => e.id === body.id), e = { ...body, updatedAt: new Date().toISOString() };
      if (i >= 0) { db[i] = e; return json(e, 200, h); } db.push(e); return json(e, 201, h);
    }
    if (method === "POST") {
      const e = db.find(x => x.id === +url.searchParams.get("id"));
      if (!e) return json({ message: "Angajatul nu exista." }, 404, h);
      Object.assign(e, body); return json(e, 200, h);
    }
    const e = db.find(x => x.id === +url.searchParams.get("id"));
    return e ? json(e, 200, h) : json({ message: "Angajatul nu exista." }, 404, h);
  };

  document.addEventListener("DOMContentLoaded", () => {
    const b = document.createElement("div");
    b.style.cssText = "background:#b45309;color:#fff;padding:6px 20px;font:13px system-ui";
    b.textContent = "Versiune DEMO pe GitHub Pages: datele sunt simulate in browser (Pages gazduieste doar fisiere statice). Sistemul real ruleaza cu Docker / in cloud.";
    document.body.prepend(b);
  });
})();
