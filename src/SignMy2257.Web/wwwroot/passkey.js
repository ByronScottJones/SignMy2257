// Runs the browser half of passkey registration and sign-in, then posts the result with its form.
document.addEventListener("click", async (event) => {
    const button = event.target.closest("button[data-passkey]");
    if (!button) {
        return;
    }
    event.preventDefault();
    const form = button.form;
    const status = form.querySelector("[data-passkey-status]");
    try {
        const create = button.dataset.passkey === "create";
        const token = form.querySelector("input[name=__RequestVerificationToken]").value;
        const response = await fetch(`/account/passkey/${create ? "creation" : "request"}-options`, {
            method: "POST",
            headers: { RequestVerificationToken: token },
        });
        if (!response.ok) {
            throw new Error("The server refused the request.");
        }
        const options = await response.json();
        const credential = create
            ? await navigator.credentials.create({
                  publicKey: PublicKeyCredential.parseCreationOptionsFromJSON(options),
              })
            : await navigator.credentials.get({ publicKey: PublicKeyCredential.parseRequestOptionsFromJSON(options) });
        form.querySelector("input[data-passkey-credential]").value = JSON.stringify(credential);
        form.requestSubmit();
    } catch (error) {
        status.textContent = `The passkey was not used. ${error.message}`;
    }
});
