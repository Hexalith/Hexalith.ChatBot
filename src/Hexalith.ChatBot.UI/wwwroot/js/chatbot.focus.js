window.HexalithChatBot = window.HexalithChatBot || {};
window.HexalithChatBot.focusElementById = (id) => {
    if (!id) {
        return;
    }

    const target = document.getElementById(id);
    if (!target) {
        return;
    }

    if (target.matches("fluent-textarea, fluent-text-input")) {
        const inner = target.shadowRoot?.querySelector("textarea, input");
        if (inner && typeof inner.focus === "function") {
            inner.focus();
            return;
        }
    }

    if (typeof target.focus === "function") {
        target.focus();
    }
};

window.HexalithChatBot.focusFirstSelector = (selector) => {
    if (!selector) {
        return;
    }

    const target = document.querySelector(selector);
    if (target && typeof target.focus === "function") {
        target.focus();
    }
};

// Fluent v5 keeps custom ARIA attributes on its host. The focused textbox is
// inside a shadow root and cannot resolve an ID or host aria-label in the surrounding document.
window.HexalithChatBot.syncAssociationErrors = (focusNote) => {
    for (const host of document.querySelectorAll(".chatbot-association-review :is(fluent-text-input, fluent-textarea)")) {
        const input = host.shadowRoot?.querySelector("input, textarea");
        if (!input) {
            continue;
        }

        const label = host.getAttribute("aria-label");
        if (label) {
            input.setAttribute("aria-label", label);
        }

        const errorId = host.getAttribute("aria-describedby")?.split(" ")[0];
        const error = errorId && document.getElementById(errorId);
        if (error && host.getAttribute("aria-invalid") === "true") {
            input.setAttribute("aria-invalid", "true");
            input.setAttribute("aria-description", error.textContent.trim());
            if (focusNote && input.matches("textarea")) {
                input.focus();
            }
        } else {
            input.removeAttribute("aria-invalid");
            input.removeAttribute("aria-description");
        }
    }
};

window.HexalithChatBot.isConversationScrolled = (threshold) => {
    const limit = typeof threshold === "number" && threshold > 0 ? threshold : 48;
    const docTop = window.scrollY || document.documentElement.scrollTop || 0;
    if (docTop > limit) {
        return true;
    }

    const scrollports = document.querySelectorAll(
        '.fluent-layout-item[area="content"], .fc-shell-content, .fluent-layout[global-scrollbar], [role="main"], main');
    for (const el of scrollports) {
        if (el && el.scrollTop > limit) {
            return true;
        }
    }

    return false;
};
