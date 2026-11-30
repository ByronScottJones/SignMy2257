// Checks the performer's forms as they are filled in and lists what is left to finish. On the signing form the
// signature box stays locked until nothing is left (REQ-SIG-5). These are basic checks for the performer's
// benefit; the server validates again.
for (const form of document.querySelectorAll("form[data-readiness]")) {
    const pad = form.querySelector("[data-signature]");
    const panel = form.querySelector("[data-blockers]");
    // A signing form with something wrong in the record has no signature box and nothing to check.
    if (!panel) {
        continue;
    }
    const list = panel.querySelector("ul");
    const summary = panel.querySelector("[data-blockers-summary]");
    const goal = panel.dataset.goal;
    const countries = new Set((form.dataset.countries ?? "").split(" "));
    const photos = new Set((form.dataset.photos ?? "").split(" ").filter(Boolean));
    const productionDate = form.dataset.productionDate;
    const touched = new Set();

    const field = (name) => form.elements[`Input.${name}`];
    const text = (name) => field(name).value.trim();
    const ticked = (name) => field(name).checked;
    const lines = (name) =>
        text(name)
            .split("\n")
            .map((line) => line.trim())
            .filter(Boolean);
    // Lengths count characters, not the two code units some of them need.
    const longer = (value, limit) => [...value].length > limit;

    // A real calendar date written as YYYY-MM-DD. Such strings sort in date order.
    const isDate = (value) => {
        if (!/^\d{4}-\d{2}-\d{2}$/.test(value)) {
            return false;
        }
        const date = new Date(`${value}T00:00:00Z`);
        return !Number.isNaN(date.getTime()) && date.toISOString().startsWith(value);
    };
    // The 18th birthday; 29 February counts from 1 March in a common year.
    const adultOn = (born) => {
        const year = Number(born.slice(0, 4)) + 18;
        const leap = (year % 4 === 0 && year % 100 !== 0) || year % 400 === 0;
        const day = born.slice(5);
        return `${year}-${day === "02-29" && !leap ? "03-01" : day}`;
    };

    const parses = (value) => {
        try {
            return Boolean(new URL(value));
        } catch {
            return false;
        }
    };

    const required = (label) => (value) => (value ? null : `Enter ${label}.`);
    const country = (label) => (value) =>
        countries.has(value.toUpperCase()) ? null : `Enter ${label} as a two-letter country code, such as US.`;
    const inNorthAmerica = () => ["US", "CA"].includes(text("Address.Country").toUpperCase());

    // Each rule names a field and returns what is wrong with it, or nothing.
    const rules = [
        [
            "FirstName",
            () => {
                if (ticked("NoFirstName")) {
                    return text("FirstName") ? 'Leave the first name empty, or clear "I have no first name".' : null;
                }
                return text("FirstName") ? null : 'Enter your legal first name, or tick "I have no first name".';
            },
        ],
        ["LastName", () => required("your legal last name")(text("LastName"))],
        ["StageName", () => required("your stage name")(text("StageName"))],
        [
            "OtherNames",
            () => {
                const names = lines("OtherNames");
                if (names.length === 0) {
                    return ticked("NoOtherNames")
                        ? null
                        : 'List every other name you have used, or tick "I have used no other name".';
                }
                if (ticked("NoOtherNames")) {
                    return 'Remove the other names, or clear "I have used no other name".';
                }
                if (names.length > 50) {
                    return "List at most 50 other names.";
                }
                return names.some((name) => longer(name, 200))
                    ? "Each other name must be at most 200 characters."
                    : null;
            },
        ],
        [
            "DateOfBirth",
            () => {
                const born = text("DateOfBirth");
                const today = new Date().toISOString().slice(0, 10);
                if (!isDate(born)) {
                    return "Enter your date of birth as YYYY-MM-DD.";
                }
                if (born <= "1900-01-01" || born > today) {
                    return "Enter a date of birth after 1900-01-01 that is not in the future.";
                }
                return adultOn(born) > today || adultOn(born) > productionDate
                    ? "You must be at least 18 today and on the date of original production."
                    : null;
            },
        ],
        ["Address.Line1", () => required("your street address")(text("Address.Line1"))],
        ["Address.City", () => required("your city")(text("Address.City"))],
        ["Address.Region", () => (inNorthAmerica() && !text("Address.Region") ? "Enter your state or region." : null)],
        [
            "Address.PostalCode",
            () => (inNorthAmerica() && !text("Address.PostalCode") ? "Enter your postal code." : null),
        ],
        ["Address.Country", () => country("your address country")(text("Address.Country"))],
        ["IdType", () => (field("IdType").value ? null : "Choose the type of ID.")],
        [
            "IdNumber",
            () => {
                const number = text("IdNumber");
                if (!number) {
                    return "Enter your ID number.";
                }
                return /^[\p{L}\p{Nd} -]+$/u.test(number)
                    ? null
                    : "ID number may hold only letters, digits, spaces, and hyphens.";
            },
        ],
        ["IdCountry", () => country("the ID issuing country")(text("IdCountry"))],
        [
            "IdExpiry",
            () => {
                const expiry = text("IdExpiry");
                if (!isDate(expiry)) {
                    return "Enter the ID expiry date as YYYY-MM-DD.";
                }
                return expiry < productionDate
                    ? "The ID must not expire before the date of original production."
                    : null;
            },
        ],
        [
            "SocialAccounts",
            () => {
                const accounts = lines("SocialAccounts");
                if (accounts.length > 20) {
                    return "List at most 20 social media accounts.";
                }
                for (const line of accounts) {
                    const [platform = "", account = "", ...rest] = line.split(",").map((part) => part.trim());
                    // A web address may itself contain commas, so only the first two separate.
                    const url = rest.join(",");
                    if (!platform || !account || longer(platform, 50) || longer(account, 100)) {
                        return "Write each social media account as: platform, account name, and optionally a web address.";
                    }
                    if (url && !(/^https?:\/\/[^\s/]+/i.test(url) && parses(url) && !longer(url, 2000))) {
                        return "A social media web address must start with http:// or https://.";
                    }
                }
                return null;
            },
        ],
        ["AcceptDataHandling", () => (ticked("AcceptDataHandling") ? null : "Accept the data handling statement.")],
        ["Attest", () => (ticked("Attest") ? null : "Certify the attestation.")],
        // Line breaks arrive as one character each, as the browser counts them here.
        ["Addendum", () => (longer(text("Addendum"), 2000) ? "The addendum must be at most 2,000 characters." : null)],
        // Each form has only some of the fields.
    ].filter(([name]) => field(name));

    // Photos are added on their own pages, so those items link there.
    const missingPhotos = () => {
        if (form.dataset.photos === undefined) {
            return [];
        }
        const idType = field("IdType").value;
        return [
            ["IdFront", "Add a photo of the front of your ID.", true],
            ["IdBack", "Add a photo of the back of your ID.", idType !== "" && idType !== "Passport"],
            ["Face", "Add a photo showing your face with the front of your ID.", true],
        ]
            .filter(([kind, , needed]) => needed && !photos.has(kind))
            .map(([kind, message]) => ({ message, href: `${form.dataset.photoPage}/${kind}` }));
    };

    // Shows a field's problem beneath it, once the performer has been there.
    const mark = (name, problem) => {
        const input = field(name);
        const id = `problem-${input.id}`;
        let note = document.getElementById(id);
        if (!note) {
            if (!problem) {
                input.removeAttribute("aria-invalid");
                return;
            }
            note = document.createElement("p");
            note.id = id;
            note.className = "field-problem";
            (input.type === "checkbox" ? input.closest("label") : input).after(note);
        }
        note.textContent = problem ?? "";
        note.hidden = !problem;
        if (problem) {
            input.setAttribute("aria-invalid", "true");
            input.setAttribute("aria-describedby", id);
        } else {
            input.removeAttribute("aria-invalid");
            input.removeAttribute("aria-describedby");
        }
    };

    let shown = null;
    const check = () => {
        const items = missingPhotos();
        for (const [name, rule] of rules) {
            const problem = rule();
            if (touched.has(name)) {
                mark(name, problem);
            }
            if (problem) {
                items.push({ message: problem, target: field(name) });
            }
        }

        if (pad) {
            pad.classList.toggle("locked", items.length > 0);
            pad.querySelector("canvas").setAttribute("aria-disabled", String(items.length > 0));
            pad.querySelector("button").disabled = items.length > 0;
        }

        // The list is rebuilt only when it changes, so it is not announced on every key press.
        const current = JSON.stringify(items.map((item) => item.message));
        if (current === shown) {
            return;
        }
        shown = current;
        summary.textContent =
            items.length === 0
                ? `Everything is complete. You can ${goal} now.`
                : `Finish ${items.length === 1 ? "this item" : `these ${items.length} items`} before you can ${goal}:`;
        panel.classList.toggle("warning", items.length > 0);
        list.replaceChildren(
            ...items.map((item) => {
                const link = document.createElement("a");
                link.textContent = item.message;
                // The page's base address would otherwise send a bare "#field" link to the home page.
                link.href = item.href ?? `${location.pathname}#${item.target.id}`;
                if (item.target) {
                    link.addEventListener("click", (event) => {
                        event.preventDefault();
                        item.target.focus();
                        item.target.scrollIntoView({ block: "center" });
                    });
                }
                const entry = document.createElement("li");
                entry.append(link);
                return entry;
            }),
        );
    };

    // A change to one field can settle another, such as a tick box beside it or the address country.
    const related = {
        NoFirstName: ["FirstName"],
        NoOtherNames: ["OtherNames"],
        "Address.Country": ["Address.Region", "Address.PostalCode"],
    };
    const visit = (event) => {
        const name = event.target.name?.replace(/^Input\./, "");
        if (!name) {
            return;
        }
        for (const each of [name, ...(related[name] ?? [])]) {
            // A related field is only marked once the performer has put something in it or been there.
            if (rules.some(([rule]) => rule === each) && (each === name || touched.has(each))) {
                touched.add(each);
            }
        }
    };
    // A problem is first shown when a field is left or changed, then follows every key press.
    for (const type of ["change", "focusout"]) {
        form.addEventListener(type, (event) => {
            visit(event);
            check();
        });
    }
    form.addEventListener("input", check);
    window.addEventListener("pageshow", check);
    panel.hidden = false;
    check();
}
