import { describe, expect, it } from "vitest";
import { load } from "./page.js";

const square = [
    [0, 0],
    [100, 0],
    [100, 100],
    [0, 100],
];

function editor({ corners = square, chosen = 0 } = {}) {
    const fields = corners
        .flatMap(([x, y], i) => [
            `<input type="number" name="Edit.X${i}" value="${x}">`,
            `<input type="number" name="Edit.Y${i}" value="${y}">`,
        ])
        .join("");
    const page = load(
        "image-editor.js",
        `<a data-leave href="invite/token">Back</a>
        <div id="upload-saved" tabindex="-1" hidden><p data-nothing-chosen></p><p data-unsaved hidden></p>
            <a data-stay href="#">Stay</a></div>
        <form data-upload><input type="file" name="photo"></form>
        <form data-editor><div data-stage><img alt=""></div>
            <input type="checkbox" data-rectangle checked><input type="range" data-zoom id="zoom" min="100" max="400" value="100">
            <output data-for="zoom"></output>
            <input type="range" name="Edit.Brightness" min="-50" max="50" value="0">
            <input type="range" name="Edit.Contrast" min="-50" max="50" value="0">
            ${fields}</form>`,
        (window) => {
            Object.defineProperty(window.HTMLInputElement.prototype, "files", { get: () => ({ length: chosen }) });
        },
    );
    const value = (name) => Number(page.find(`[name="Edit.${name}"]`).value);
    const handle = (i) => page.window.document.querySelectorAll(".corner")[i];
    const key = (i, name, shiftKey = false) => page.fire(handle(i), "keydown", { key: name, shiftKey });
    const set = (name, text) => {
        const field = page.find(`[name="Edit.${name}"]`);
        field.value = text;
        page.fire(field, "input");
    };
    return { ...page, value, handle, key, set, panel: () => page.find("#upload-saved") };
}

describe("the photo editor", () => {
    it("adds four labelled corner buttons and an outline", () => {
        const page = editor();
        expect(page.handle(0).getAttribute("aria-label")).toBe("Top left corner. Use the arrow keys to move it.");
        expect(page.find("polygon").getAttribute("points")).toBe("0,0 100,0 100,100 0,100");
        expect(page.find("[data-editor]").classList.contains("scripted")).toBe(true);
    });

    it("moves a corner by key, keeping the rectangle", () => {
        const page = editor();
        page.key(0, "ArrowRight", true);
        page.key(0, "ArrowDown");
        expect([page.value("X0"), page.value("Y0")]).toEqual([5, 0.5]);
        expect([page.value("X3"), page.value("Y1")]).toEqual([5, 0.5]);
    });

    it("keeps corners inside the picture and ignores other keys", () => {
        const page = editor();
        page.key(0, "ArrowLeft");
        expect(page.key(0, "a").defaultPrevented).toBe(false);
        expect(page.value("X0")).toBe(0);
    });

    it("moves one corner alone when the rectangle is off, and squares them up when it is on again", () => {
        const page = editor();
        const rectangle = page.find("[data-rectangle]");
        rectangle.checked = false;
        page.key(0, "ArrowRight", true);
        expect(page.value("X3")).toBe(0);
        rectangle.checked = true;
        page.fire(rectangle, "change");
        expect([page.value("X0"), page.value("X3"), page.value("X1")]).toEqual([0, 0, 100]);
    });

    it("starts with the rectangle off for a tilted selection", () => {
        const page = editor({
            corners: [
                [5, 0],
                [100, 10],
                [90, 100],
                [0, 90],
            ],
        });
        expect(page.find("[data-rectangle]").checked).toBe(false);
    });

    it("previews brightness and contrast", () => {
        const page = editor();
        page.set("Brightness", "20");
        page.set("Contrast", "-10");
        expect(page.find("img").style.filter).toBe("brightness(1.2) contrast(0.9)");
    });

    it("asks before uploading nothing", () => {
        const page = editor();
        expect(page.fire(page.find("[data-upload]"), "submit").defaultPrevented).toBe(true);
        expect(page.panel().hidden).toBe(false);
        expect(page.find("[data-nothing-chosen]").hidden).toBe(false);
        expect(page.find("[data-unsaved]").hidden).toBe(true);
        page.fire(page.find("[data-stay]"), "click");
        expect(page.panel().hidden).toBe(true);
    });

    it("uploads a chosen file without asking", () => {
        const page = editor({ chosen: 1 });
        expect(page.fire(page.find("[data-upload]"), "submit").defaultPrevented).toBe(false);
    });

    it("asks before leaving only when adjustments are unsaved", () => {
        const page = editor();
        const leave = page.find("[data-leave]");
        // Stop jsdom from following the link.
        page.window.document.addEventListener("click", (event) => event.preventDefault());
        page.fire(leave, "click");
        expect(page.panel().hidden).toBe(true);
        page.set("Brightness", "20");
        page.fire(leave, "click");
        expect(page.panel().hidden).toBe(false);
        expect(page.find("[data-unsaved]").hidden).toBe(false);
        expect(page.find("[data-nothing-chosen]").hidden).toBe(true);
    });
});
