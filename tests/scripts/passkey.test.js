import { describe, expect, it, vi } from "vitest";
import { load } from "./page.js";

function page(kind, { ok = true, refuse } = {}) {
    const calls = { fetch: [], submitted: 0 };
    const loaded = load(
        "passkey.js",
        `<form><input type="hidden" name="__RequestVerificationToken" value="antiforgery">
            <input type="hidden" data-passkey-credential>
            <button type="button" data-passkey="${kind}"><span>Use a passkey</span></button>
            <p data-passkey-status></p></form><button type="button" id="plain">Other</button>`,
        (window) => {
            window.fetch = async (url, options) => {
                calls.fetch.push([url, options]);
                return { ok, json: async () => ({ challenge: "c" }) };
            };
            window.PublicKeyCredential = {
                parseCreationOptionsFromJSON: (options) => options,
                parseRequestOptionsFromJSON: (options) => options,
            };
            const answer = (made) => async () => {
                if (refuse) {
                    throw new Error(refuse);
                }
                return { made };
            };
            Object.defineProperty(window.navigator, "credentials", {
                value: { create: answer("created"), get: answer("fetched") },
            });
            window.HTMLFormElement.prototype.requestSubmit = () => calls.submitted++;
        },
    );
    const press = () => loaded.fire(loaded.find("[data-passkey] span"), "click");
    const credential = () => loaded.find("[data-passkey-credential]").value;
    const status = () => loaded.find("[data-passkey-status]").textContent;
    return { ...loaded, calls, press, credential, status };
}

describe("passkeys", () => {
    it.each([
        ["create", "/account/passkey/creation-options", "created"],
        ["get", "/account/passkey/request-options", "fetched"],
    ])("sends the %s result with its form", async (kind, url, made) => {
        const form = page(kind);
        expect(form.press().defaultPrevented).toBe(true);
        await vi.waitFor(() => expect(form.calls.submitted).toBe(1));
        expect(form.calls.fetch[0][0]).toBe(url);
        expect(form.calls.fetch[0][1].headers.RequestVerificationToken).toBe("antiforgery");
        expect(JSON.parse(form.credential())).toEqual({ made });
    });

    it("says so when the server refuses", async () => {
        const form = page("get", { ok: false });
        form.press();
        await vi.waitFor(() => expect(form.status()).toBe("The passkey was not used. The server refused the request."));
        expect(form.calls.submitted).toBe(0);
    });

    it("says so when the visitor or device refuses", async () => {
        const form = page("create", { refuse: "Cancelled." });
        form.press();
        await vi.waitFor(() => expect(form.status()).toBe("The passkey was not used. Cancelled."));
        expect(form.credential()).toBe("");
    });

    it("leaves other buttons alone", () => {
        const form = page("get");
        expect(form.fire(form.find("#plain"), "click").defaultPrevented).toBe(false);
        expect(form.calls.fetch).toEqual([]);
    });
});
