// Stand-in for the documented GIPHY search/trending contract; IDs are synthetic.
const http = require("node:http");
http.createServer((req, res) => {
  const url = new URL(req.url, "http://mock");
  const send = (status, body) => { res.writeHead(status, { "Content-Type": "application/json" }); res.end(JSON.stringify(body)); };
  if (req.method !== "GET" || !["/v1/gifs/search", "/v1/gifs/trending"].includes(url.pathname)) return send(501, { error: "Endpoint not modeled" });
  const params = url.searchParams;
  if (params.get("api_key") !== "simulation-only" || params.get("rating") !== "g" || params.get("limit") !== "24" || !/^\d+$/.test(params.get("offset"))) return send(422, { meta: { status: 422, msg: "Invalid request contract" } });
  const query = params.get("q");
  if (url.pathname.endsWith("search") && !query) return send(400, { meta: { status: 400, msg: "Missing q" } });
  if (query === "simulate-rate-limit") return send(429, { meta: { status: 429, msg: "Rate limit reached" } });
  if (query === "simulate-error") return send(503, { meta: { status: 503, msg: "Unavailable" } });
  if (query === "simulate-malformed") { res.writeHead(200, { "Content-Type": "application/json" }); return res.end("not json"); }
  const offset = Number(params.get("offset"));
  const all = query === "simulate-empty" ? [] : [1, 2, 3].map((id) => ({
    id: `testgif${id}`, title: query || "Trending reaction", images: { fixed_width: { url: `https://media.giphy.com/media/testgif${id}/200w.gif?cid=keep-this-query`, width: "200", height: "150" } },
  }));
  const data = all.slice(offset, offset + 2);
  send(200, { data, pagination: { total_count: all.length, count: data.length, offset }, meta: { status: 200, msg: "OK" } });
}).listen(process.env.PORT || 4511);
