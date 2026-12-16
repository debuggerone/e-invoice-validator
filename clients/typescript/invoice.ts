import { operations } from "./operations.js";

export function request(base: string, token: string, operation: keyof typeof operations, options: {
    body?: BodyInit, media?: string, path?: Record<string, string>, query?: URLSearchParams,
    signal?: AbortSignal, background?: boolean
} = {}) {
    const [method, route] = operations[operation];
    const path = route.replace(/\{(\w+)\}/g, (_, key) => {
        if (!options.path?.[key]) throw new Error("Missing " + key);
        return encodeURIComponent(options.path[key]);
    });
    const headers = new Headers({Authorization: "Bearer " + token, "Content-Type": options.media ?? "application/xml"});
    if (options.background) headers.set("Prefer", "respond-async");
    return fetch(base.replace(/\/$/, "") + path + (options.query ? "?" + options.query : ""), {
        method, headers, body: options.body, redirect: "error", signal: options.signal ?? AbortSignal.timeout(30000)
    });
}

export async function* rows(response: Response) {
    if (response.status !== 200 || !response.body || !response.headers.get("content-type")?.startsWith("application/x-ndjson"))
        throw new Error(await response.text());
    const reader = response.body.pipeThrough(new TextDecoderStream()).getReader();
    let pending = "";
    try {
        for (;;) {
            const {done, value} = await reader.read();
            if (done) break;
            const lines = (pending + value).split("\n");
            pending = lines.pop()!;
            for (const line of lines) yield JSON.parse(line);
        }
        if (pending) throw new Error("Truncated validation stream");
    } finally { await reader.cancel(); }
}
