/**
 * Cloudflare Worker: Google Drive download redirect & click counter.
 *
 * Routes:
 *   GET /             -> Health check + available link slugs
 *   GET /stats        -> JSON { total_clicks, links: { slug: count } }
 *   GET /<slug>       -> 302 redirect to Google Drive (increments KV counter via waitUntil)
 */

export const LINKS = {
  "v4.2-pc-lite":
    "https://drive.google.com/file/d/144wpRsiN0O4dCPFkzwcwrfFgXONGgCq4/view?usp=sharing",
  "v4.2-pc-enhanced":
    "https://drive.google.com/file/d/1D5P2gl2S7CM0XSKDiYgwDYf5cqttyyCj/view?usp=sharing",
  "v4.2-android-lite":
    "https://drive.google.com/file/d/1xLQUsHAmRqggBsJV7WXIbdWJKRurUkSH/view?usp=sharing",
  "v4.2-android-enhanced":
    "https://drive.google.com/file/d/1gxgoQ1r9K0nkC3HpS16Um_aFYM3yC5jP/view?usp=sharing",
  "v4.2-converter":
    "https://drive.google.com/file/d/1-IDkf0dmqLkaIBYpWeSGc36VwwVnNsDd/view?usp=sharing",
  "v4.2-folder":
    "https://drive.google.com/drive/folders/15vrqygRWKA7mjRTIfQx9PrROhqHS4jCO?usp=sharing",
  "releases-folder":
    "https://drive.google.com/drive/folders/1BK-rXgwEvcMMiHCLsjI6xRRbH0_JEIu7?usp=sharing",
};

const BOT_UA_PATTERN =
  /bot|crawler|spider|slurp|facebookexternalhit|discordbot|twitterbot|whatsapp|telegrambot|preview|curl|wget|python-requests/i;

function isCountableRequest(request) {
  if (request.method !== "GET") return false;
  const purpose = (
    request.headers.get("Purpose") ||
    request.headers.get("Sec-Purpose") ||
    ""
  ).toLowerCase();
  if (purpose.includes("prefetch")) return false;
  const ua = request.headers.get("User-Agent") || "";
  if (BOT_UA_PATTERN.test(ua)) return false;
  return true;
}

async function incrementCount(kv, slug) {
  const key = `count:${slug}`;
  const current = parseInt((await kv.get(key)) || "0", 10);
  await kv.put(key, String(current + 1));
}

async function buildStatsResponse(kv) {
  const slugs = Object.keys(LINKS);
  const values = await Promise.all(
    slugs.map((slug) => kv.get(`count:${slug}`))
  );
  const links = {};
  let total = 0;
  for (let i = 0; i < slugs.length; i++) {
    const count = parseInt(values[i] || "0", 10);
    links[slugs[i]] = count;
    total += count;
  }
  return new Response(
    JSON.stringify({ total_clicks: total, links }, null, 2) + "\n",
    {
      headers: {
        "Content-Type": "application/json; charset=utf-8",
        "Cache-Control": "no-store",
        "Access-Control-Allow-Origin": "*",
      },
    }
  );
}

export default {
  async fetch(request, env, ctx) {
    const url = new URL(request.url);
    const path = url.pathname.replace(/^\/+|\/+$/g, "");

    if (path === "") {
      return new Response(
        JSON.stringify(
          {
            service: "pvz-fusion-gdrive-counter",
            stats: `${url.origin}/stats`,
            links: Object.keys(LINKS),
          },
          null,
          2
        ) + "\n",
        { headers: { "Content-Type": "application/json; charset=utf-8" } }
      );
    }

    if (path === "stats") {
      return buildStatsResponse(env.CLICKS);
    }

    const target = LINKS[path];
    if (!target) {
      return new Response("Not found", { status: 404 });
    }

    if (isCountableRequest(request)) {
      ctx.waitUntil(incrementCount(env.CLICKS, path));
    }

    return Response.redirect(target, 302);
  },
};
