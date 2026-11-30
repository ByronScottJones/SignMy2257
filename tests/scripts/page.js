// Loads one of the application's browser scripts into a fresh page, as the server's markup would.
import { readFileSync } from "node:fs";
import { JSDOM } from "jsdom";

const folder = new URL("../../src/SignMy2257.Web/wwwroot/", import.meta.url);

// The prepare step stands in for browser features jsdom lacks, and runs before the script does.
export function load(script, body, prepare = () => {}) {
    const { window } = new JSDOM(`<!doctype html><html lang="en"><body>${body}</body></html>`, {
        url: "https://signmy2257.test/invite/token/details",
        runScripts: "outside-only",
    });
    window.HTMLElement.prototype.scrollIntoView = () => {};
    prepare(window);
    window.eval(readFileSync(new URL(script, folder), "utf8"));
    const find = (selector) => window.document.querySelector(selector);
    const fire = (target, type, properties = {}) => {
        const event = new window.Event(type, { bubbles: true, cancelable: true });
        Object.assign(event, properties);
        target.dispatchEvent(event);
        return event;
    };
    return { window, find, fire };
}
