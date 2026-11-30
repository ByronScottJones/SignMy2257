import { describe, expect, it } from "vitest";
import { load } from "./page.js";

const names = [
    "FirstName",
    "MiddleName",
    "LastName",
    "StageName",
    "DateOfBirth",
    "Address.Line1",
    "Address.City",
    "Address.Region",
    "Address.PostalCode",
    "Address.Country",
    "IdNumber",
    "IdCountry",
    "IdExpiry",
];

const complete = {
    FirstName: "Test",
    LastName: "Person",
    StageName: "Example",
    DateOfBirth: "1990-05-17",
    "Address.Line1": "1 Example Street",
    "Address.City": "Sampletown",
    "Address.Region": "CA",
    "Address.PostalCode": "90000",
    "Address.Country": "US",
    IdNumber: "X1234567",
    IdCountry: "US",
    IdExpiry: "2030-01-01",
};

const box = (name) => `<label><input type="checkbox" id="${name}" name="Input.${name}"> ${name}</label>`;

function details({ values = {}, photos = "IdFront Face" } = {}) {
    const inputs = names.map((name) => `<input id="${name.replace(".", "_")}" name="Input.${name}">`).join("");
    const page = load(
        "readiness.js",
        `<form data-readiness data-production-date="2026-06-01" data-countries="US CA GB"
               data-photos="${photos}" data-photo-page="invite/token/photos">
            ${inputs}
            <textarea id="OtherNames" name="Input.OtherNames"></textarea>
            <textarea id="SocialAccounts" name="Input.SocialAccounts"></textarea>
            <select id="IdType" name="Input.IdType"><option value=""></option>
                <option value="Passport">Passport</option><option value="DriverLicense">Driver license</option></select>
            ${box("NoFirstName")}${box("NoOtherNames")}
            <div data-blockers data-goal="continue" hidden><p data-blockers-summary></p><ul></ul></div>
        </form>`,
    );
    const field = (name) => page.find(`[name="Input.${name}"]`);
    const set = (name, value) => {
        field(name).value = value;
        page.fire(field(name), "input");
        page.fire(field(name), "change");
    };
    const tick = (name, ticked = true) => {
        field(name).checked = ticked;
        page.fire(field(name), "change");
    };
    for (const [name, value] of Object.entries({ ...complete, ...values })) {
        set(name, value);
    }
    set("IdType", values.IdType ?? "Passport");
    tick("NoOtherNames");
    const items = () => [...page.window.document.querySelectorAll("[data-blockers] li")].map((li) => li.textContent);
    const summary = () => page.find("[data-blockers-summary]").textContent;
    return { ...page, field, set, tick, items, summary };
}

describe("the details form", () => {
    it("lists every unfinished item on an empty form and shows no field problem yet", () => {
        const page = load(
            "readiness.js",
            `<form data-readiness><input id="LastName" name="Input.LastName">
                <div data-blockers data-goal="continue" hidden><p data-blockers-summary></p><ul></ul></div></form>`,
        );
        expect(page.find("[data-blockers]").hidden).toBe(false);
        expect(page.find("[data-blockers-summary]").textContent).toBe("Finish this item before you can continue:");
        expect(page.find("li").textContent).toBe("Enter your legal last name.");
        expect(page.find(".field-problem")).toBeNull();
    });

    it("reports nothing left for a complete record", () => {
        const form = details();
        expect(form.items()).toEqual([]);
        expect(form.summary()).toBe("Everything is complete. You can continue now.");
    });

    it("shows a problem beneath a field once it is left, and removes it when fixed", () => {
        const form = details();
        form.set("LastName", "  ");
        expect(form.find("#problem-LastName").textContent).toBe("Enter your legal last name.");
        expect(form.field("LastName").getAttribute("aria-invalid")).toBe("true");
        form.set("LastName", "Person");
        expect(form.find("#problem-LastName").hidden).toBe(true);
        expect(form.field("LastName").hasAttribute("aria-invalid")).toBe(false);
    });

    it("moves to a field when its item is chosen", () => {
        const form = details({ values: { StageName: "" } });
        form.fire(form.find("li a"), "click");
        expect(form.window.document.activeElement).toBe(form.field("StageName"));
    });

    it.each([
        ["DateOfBirth", "17/05/1990", "Enter your date of birth as YYYY-MM-DD."],
        ["DateOfBirth", "2026-02-30", "Enter your date of birth as YYYY-MM-DD."],
        ["DateOfBirth", "1900-01-01", "Enter a date of birth after 1900-01-01 that is not in the future."],
        ["DateOfBirth", "2999-01-01", "Enter a date of birth after 1900-01-01 that is not in the future."],
        ["DateOfBirth", "2008-06-02", "You must be at least 18 today and on the date of original production."],
        ["IdNumber", "12#4", "ID number may hold only letters, digits, spaces, and hyphens."],
        ["IdCountry", "ZZ", "Enter the ID issuing country as a two-letter country code, such as US."],
        ["IdExpiry", "2026-05-31", "The ID must not expire before the date of original production."],
        ["Address.Region", "", "Enter your state or region."],
        ["Address.PostalCode", "", "Enter your postal code."],
        ["OtherNames", "x".repeat(201), 'Remove the other names, or clear "I have used no other name".'],
        [
            "SocialAccounts",
            "OnlyPlatform",
            "Write each social media account as: platform, account name, and optionally a web address.",
        ],
        [
            "SocialAccounts",
            "Site,name,ftp://example.com",
            "A social media web address must start with http:// or https://.",
        ],
        ["SocialAccounts", Array(21).fill("Site,name").join("\n"), "List at most 20 social media accounts."],
    ])("refuses %s of %j", (name, value, problem) => {
        const form = details();
        form.set(name, value);
        expect(form.items()).toEqual([problem]);
    });

    it.each([
        ["DateOfBirth", "2008-06-01"],
        ["IdExpiry", "2026-06-01"],
        ["SocialAccounts", "Site,name,https://example.com/a,b"],
        ["IdNumber", "Ä-12 34"],
    ])("accepts %s of %j", (name, value) => {
        const form = details();
        form.set(name, value);
        expect(form.items()).toEqual([]);
    });

    it.each([
        ["2022-02-28", ["You must be at least 18 today and on the date of original production."]],
        ["2022-03-01", []],
    ])("counts a 29 February birthday from 1 March in a common year (%s)", (productionDate, problems) => {
        const page = load(
            "readiness.js",
            `<form data-readiness data-production-date="${productionDate}">
                <input id="DateOfBirth" name="Input.DateOfBirth" value="2004-02-29">
                <div data-blockers data-goal="continue" hidden><p data-blockers-summary></p><ul></ul></div></form>`,
        );
        expect([...page.window.document.querySelectorAll("li")].map((li) => li.textContent)).toEqual(problems);
    });

    it("asks for other names unless there are none", () => {
        const form = details();
        form.tick("NoOtherNames", false);
        expect(form.items()).toEqual(['List every other name you have used, or tick "I have used no other name".']);
        form.set("OtherNames", Array(51).fill("Name").join("\n"));
        expect(form.items()).toEqual(["List at most 50 other names."]);
        form.set("OtherNames", "x".repeat(201));
        expect(form.items()).toEqual(["Each other name must be at most 200 characters."]);
    });

    it("allows no first name only when the field is empty", () => {
        const form = details();
        form.tick("NoFirstName");
        expect(form.items()).toEqual(['Leave the first name empty, or clear "I have no first name".']);
        form.set("FirstName", "");
        expect(form.items()).toEqual([]);
    });

    it("needs no region or postal code outside the United States and Canada", () => {
        const form = details({ values: { "Address.Country": "GB", "Address.Region": "", "Address.PostalCode": "" } });
        expect(form.items()).toEqual([]);
    });

    it("links to the missing photo pages, and asks for the back unless the ID is a passport", () => {
        const form = details({ photos: "" });
        expect(form.items()).toHaveLength(2);
        form.set("IdType", "DriverLicense");
        expect(form.items()).toContain("Add a photo of the back of your ID.");
        expect(form.find("li a").getAttribute("href")).toBe("invite/token/photos/IdFront");
    });
});

describe("the signing form", () => {
    const signing = () =>
        load(
            "readiness.js",
            `<form data-readiness>
                <label><input type="checkbox" id="Attest" name="Input.Attest"> Certify</label>
                <textarea id="Addendum" name="Input.Addendum"></textarea>
                <fieldset data-signature><div data-blockers data-goal="sign" hidden><p data-blockers-summary></p><ul></ul></div>
                <canvas></canvas><button type="button">Clear</button></fieldset></form>`,
        );

    it("locks the signature box until nothing is left", () => {
        const page = signing();
        expect(page.find("[data-signature]").classList.contains("locked")).toBe(true);
        expect(page.find("button").disabled).toBe(true);
        page.find("#Attest").checked = true;
        page.fire(page.find("#Attest"), "change");
        expect(page.find("[data-signature]").classList.contains("locked")).toBe(false);
        expect(page.find("canvas").getAttribute("aria-disabled")).toBe("false");
    });

    it("locks it again for an addendum that is too long", () => {
        const page = signing();
        page.find("#Attest").checked = true;
        page.find("#Addendum").value = "x".repeat(2001);
        page.fire(page.find("#Addendum"), "input");
        expect(page.find("li").textContent).toBe("The addendum must be at most 2,000 characters.");
        expect(page.find("button").disabled).toBe(true);
    });

    it("does nothing when the record has no signature panel", () => {
        const page = load("readiness.js", `<form data-readiness><input name="Input.Attest" type="checkbox"></form>`);
        expect(page.find("li")).toBeNull();
    });
});
