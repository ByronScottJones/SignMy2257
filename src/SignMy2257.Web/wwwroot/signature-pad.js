// Draws the performer's signature and sends it with the form. Any later change to the form clears it.
for (const pad of document.querySelectorAll("[data-signature]")) {
    const canvas = pad.querySelector("canvas");
    const field = pad.querySelector("input[type=hidden]");
    const status = pad.querySelector("[data-signature-status]");
    const context = canvas.getContext("2d");
    let drawing = false;
    let signed = false;

    const clear = (message) => {
        context.fillStyle = "#ffffff";
        context.fillRect(0, 0, canvas.width, canvas.height);
        context.strokeStyle = "#000000";
        context.lineWidth = 6;
        context.lineCap = "round";
        context.lineJoin = "round";
        signed = false;
        field.value = "";
        status.textContent = message;
    };
    // The canvas keeps its own size; positions are scaled from the size shown on screen.
    const point = (event) => {
        const box = canvas.getBoundingClientRect();
        return [
            ((event.clientX - box.left) * canvas.width) / box.width,
            ((event.clientY - box.top) * canvas.height) / box.height,
        ];
    };

    canvas.addEventListener("pointerdown", (event) => {
        // The form checks lock the box while something is still unfinished.
        if (pad.classList.contains("locked")) {
            return;
        }
        event.preventDefault();
        canvas.setPointerCapture(event.pointerId);
        drawing = true;
        const [x, y] = point(event);
        context.beginPath();
        context.moveTo(x, y);
        status.textContent = "";
    });
    canvas.addEventListener("pointermove", (event) => {
        if (!drawing) {
            return;
        }
        context.lineTo(...point(event));
        context.stroke();
        signed = true;
    });
    for (const type of ["pointerup", "pointercancel"]) {
        canvas.addEventListener(type, () => {
            drawing = false;
        });
    }
    pad.querySelector("button").addEventListener("click", () => clear("Signature cleared."));
    pad.closest("form").addEventListener("input", () => {
        if (signed) {
            clear("Your signature was cleared because the form changed. Sign again.");
        }
    });
    pad.closest("form").addEventListener("submit", () => {
        field.value = signed && !pad.classList.contains("locked") ? canvas.toDataURL("image/png") : "";
    });
    clear("");
    pad.classList.add("scripted");
}
