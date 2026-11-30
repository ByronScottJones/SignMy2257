// Live preview for the photo editor. The server applies the same adjustments when they are saved.
for (const editor of document.querySelectorAll("[data-editor]")) {
    const stage = editor.querySelector("[data-stage]");
    const image = stage.querySelector("img");
    const input = (name) => editor.querySelector(`[name="Edit.${name}"]`);
    const rectangle = editor.querySelector("[data-rectangle]");
    const zoom = editor.querySelector("[data-zoom]");
    const labels = ["Top left", "Top right", "Bottom right", "Bottom left"];
    // In a rectangle, the corners that share a side with each corner: [same x, same y].
    const partners = [
        [3, 1],
        [2, 0],
        [1, 3],
        [0, 2],
    ];
    const clamp = (value) => Math.min(100, Math.max(0, value));
    const read = (i) => ({ x: Number(input(`X${i}`).value), y: Number(input(`Y${i}`).value) });
    const write = (i, point) => {
        input(`X${i}`).value = clamp(point.x).toFixed(2);
        input(`Y${i}`).value = clamp(point.y).toFixed(2);
    };

    const svg = document.createElementNS("http://www.w3.org/2000/svg", "svg");
    svg.setAttribute("viewBox", "0 0 100 100");
    svg.setAttribute("preserveAspectRatio", "none");
    svg.setAttribute("aria-hidden", "true");
    const outline = document.createElementNS(svg.namespaceURI, "polygon");
    svg.append(outline);
    stage.append(svg);

    const handles = labels.map((label, i) => {
        const handle = document.createElement("button");
        handle.type = "button";
        handle.className = "corner";
        handle.setAttribute("aria-label", `${label} corner. Use the arrow keys to move it.`);
        stage.append(handle);
        return handle;
    });

    const draw = () => {
        const points = handles.map((handle, i) => {
            const point = read(i);
            handle.style.left = `${point.x}%`;
            handle.style.top = `${point.y}%`;
            return `${point.x},${point.y}`;
        });
        outline.setAttribute("points", points.join(" "));
        const brightness = 1 + Number(input("Brightness").value) / 100;
        const contrast = 1 + Number(input("Contrast").value) / 100;
        image.style.filter = `brightness(${brightness}) contrast(${contrast})`;
        stage.style.width = `${zoom.value}%`;
        for (const output of editor.querySelectorAll("output[data-for]")) {
            output.textContent = editor.querySelector(`#${output.dataset.for}`).value;
        }
    };

    const move = (i, point) => {
        write(i, point);
        if (rectangle.checked) {
            const [sameX, sameY] = partners[i];
            write(sameX, { x: point.x, y: read(sameX).y });
            write(sameY, { x: read(sameY).x, y: point.y });
        }
        draw();
    };

    handles.forEach((handle, i) => {
        handle.addEventListener("pointerdown", (event) => {
            event.preventDefault();
            handle.focus();
            handle.setPointerCapture(event.pointerId);
        });
        handle.addEventListener("pointermove", (event) => {
            if (!handle.hasPointerCapture(event.pointerId)) {
                return;
            }
            const box = stage.getBoundingClientRect();
            move(i, {
                x: clamp(((event.clientX - box.left) / box.width) * 100),
                y: clamp(((event.clientY - box.top) / box.height) * 100),
            });
        });
        handle.addEventListener("keydown", (event) => {
            const step = event.shiftKey ? 5 : 0.5;
            const change = { ArrowLeft: [-step, 0], ArrowRight: [step, 0], ArrowUp: [0, -step], ArrowDown: [0, step] }[
                event.key
            ];
            if (change) {
                event.preventDefault();
                const point = read(i);
                move(i, { x: clamp(point.x + change[0]), y: clamp(point.y + change[1]) });
            }
        });
    });

    // Switching to a rectangle keeps the area around the chosen points.
    rectangle.addEventListener("change", () => {
        if (rectangle.checked) {
            const points = [0, 1, 2, 3].map(read);
            const xs = points.map((p) => p.x);
            const ys = points.map((p) => p.y);
            const [left, right, top, bottom] = [Math.min(...xs), Math.max(...xs), Math.min(...ys), Math.max(...ys)];
            [
                [left, top],
                [right, top],
                [right, bottom],
                [left, bottom],
            ].forEach(([x, y], i) => write(i, { x, y }));
        }
        draw();
    });

    const same = (a, b) => Math.abs(a - b) < 0.01;
    const [p0, p1, p2, p3] = [0, 1, 2, 3].map(read);
    rectangle.checked = same(p0.y, p1.y) && same(p1.x, p2.x) && same(p2.y, p3.y) && same(p3.x, p0.x);
    editor.addEventListener("input", draw);
    editor.classList.add("scripted");
    draw();

    // Leaving, or pressing upload with nothing chosen, asks first and keeps what is on the page.
    const panel = document.querySelector("#upload-saved");
    const upload = document.querySelector("form[data-upload]");
    const values = () => [...editor.querySelectorAll('input[name^="Edit."]')].map((field) => Number(field.value));
    const saved = values();
    const unsaved = () => values().some((value, i) => Math.abs(value - saved[i]) >= 0.01);
    const ask = (nothingChosen) => {
        panel.querySelector("[data-nothing-chosen]").hidden = !nothingChosen;
        panel.querySelector("[data-unsaved]").hidden = !unsaved();
        panel.hidden = false;
        panel.focus();
        panel.scrollIntoView({ block: "nearest" });
    };

    upload.addEventListener("submit", (event) => {
        if (upload.elements.photo.files.length === 0) {
            event.preventDefault();
            ask(true);
        }
    });
    document.querySelector("a[data-leave]").addEventListener("click", (event) => {
        if (unsaved()) {
            event.preventDefault();
            ask(false);
        }
    });
    panel.querySelector("[data-stay]").addEventListener("click", (event) => {
        event.preventDefault();
        panel.hidden = true;
    });
}
