import { describe, expect, it } from "vitest";
import { load } from "./page.js";

function pad() {
    const strokes = [];
    const page = load(
        "signature-pad.js",
        `<form><input id="other"><fieldset data-signature><canvas width="1200" height="400"></canvas>
            <input type="hidden" name="Signature"><button type="button">Clear signature</button>
            <p data-signature-status></p></fieldset></form>`,
        (window) => {
            // jsdom draws nothing, so the drawing calls are recorded instead.
            window.HTMLCanvasElement.prototype.getContext = () => ({
                fillRect() {},
                beginPath() {},
                moveTo: (x, y) => strokes.push([x, y]),
                lineTo: (x, y) => strokes.push([x, y]),
                stroke() {},
            });
            window.HTMLCanvasElement.prototype.toDataURL = () => "data:image/png;base64,drawn";
            window.HTMLCanvasElement.prototype.setPointerCapture = () => {};
            window.HTMLCanvasElement.prototype.getBoundingClientRect = () => ({
                left: 10,
                top: 20,
                width: 600,
                height: 200,
            });
        },
    );
    const canvas = page.find("canvas");
    const draw = () => {
        page.fire(canvas, "pointerdown", { clientX: 10, clientY: 20 });
        page.fire(canvas, "pointermove", { clientX: 310, clientY: 120 });
        page.fire(canvas, "pointerup");
    };
    const submit = () => {
        page.fire(page.find("form"), "submit");
        return page.find("input[type=hidden]").value;
    };
    return { ...page, strokes, draw, submit, status: () => page.find("[data-signature-status]").textContent };
}

describe("the signature box", () => {
    it("scales pointer positions to the canvas and sends the drawing", () => {
        const box = pad();
        box.draw();
        expect(box.strokes).toEqual([
            [0, 0],
            [600, 200],
        ]);
        expect(box.submit()).toBe("data:image/png;base64,drawn");
        expect(box.find("[data-signature]").classList.contains("scripted")).toBe(true);
    });

    it("sends nothing when nothing was drawn, including after a press without movement", () => {
        const box = pad();
        box.fire(box.find("canvas"), "pointerdown", { clientX: 10, clientY: 20 });
        expect(box.submit()).toBe("");
    });

    it("ignores movement after the pointer is lifted or cancelled", () => {
        const box = pad();
        box.fire(box.find("canvas"), "pointerdown", { clientX: 10, clientY: 20 });
        box.fire(box.find("canvas"), "pointercancel");
        box.fire(box.find("canvas"), "pointermove", { clientX: 50, clientY: 50 });
        expect(box.submit()).toBe("");
    });

    it("cannot be drawn on or sent while locked", () => {
        const box = pad();
        box.draw();
        box.find("[data-signature]").classList.add("locked");
        expect(box.submit()).toBe("");
        const before = box.strokes.length;
        box.draw();
        expect(box.strokes).toHaveLength(before);
    });

    it("clears on request", () => {
        const box = pad();
        box.draw();
        box.fire(box.find("button"), "click");
        expect(box.status()).toBe("Signature cleared.");
        expect(box.submit()).toBe("");
    });

    it("clears a signature when the form changes, and says nothing when there was none", () => {
        const box = pad();
        box.fire(box.find("#other"), "input");
        expect(box.status()).toBe("");
        box.draw();
        box.fire(box.find("#other"), "input");
        expect(box.status()).toBe("Your signature was cleared because the form changed. Sign again.");
        expect(box.submit()).toBe("");
    });
});
