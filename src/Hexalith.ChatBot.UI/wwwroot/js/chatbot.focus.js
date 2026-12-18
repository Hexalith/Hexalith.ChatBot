window.HexalithChatBot = window.HexalithChatBot || {};
window.HexalithChatBot.focusElementById = (id) => {
    if (!id) {
        return;
    }

    const target = document.getElementById(id);
    if (target && typeof target.focus === "function") {
        target.focus();
    }
};

// Fluent v5 keeps custom ARIA attributes on its host. The focused textbox is
// inside a shadow root and cannot resolve an ID in the surrounding document.
window.HexalithChatBot.syncAssociationErrors = () => {
    for (const host of document.querySelectorAll(".chatbot-association-review fluent-text-input")) {
        const input = host.shadowRoot?.querySelector("input");
        if (!input) {
            continue;
        }

        const errorId = host.getAttribute("aria-describedby")?.split(" ")[0];
        const error = errorId && document.getElementById(errorId);
        if (error && host.getAttribute("aria-invalid") === "true") {
            input.setAttribute("aria-invalid", "true");
            input.setAttribute("aria-description", error.textContent.trim());
        } else {
            input.removeAttribute("aria-invalid");
            input.removeAttribute("aria-description");
        }
    }
};
