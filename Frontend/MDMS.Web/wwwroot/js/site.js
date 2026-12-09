(() => {
    const root = document.documentElement;
    const themeToggle = document.getElementById("theme-toggle");
    const menuToggle = document.getElementById("menu-toggle");
    const sidebar = document.getElementById("app-sidebar");
    document.querySelectorAll("dialog[data-auto-open='true']").forEach((dialog) => {
        if (dialog instanceof HTMLDialogElement && !dialog.open) {
            dialog.showModal();
        }
    });
    try {
        const savedTheme = localStorage.getItem("meterwise-theme");
        if (savedTheme === "light" || savedTheme === "dark") {
            root.dataset.theme = savedTheme;
        }
    } catch {
        // The default light theme remains available when storage is disabled.
    }

    themeToggle?.addEventListener("click", () => {
        const nextTheme = root.dataset.theme === "dark" ? "light" : "dark";
        root.dataset.theme = nextTheme;
        try {
            localStorage.setItem("meterwise-theme", nextTheme);
        } catch {
            // The theme still applies for the current page when storage is disabled.
        }
    });

    const readingDateFilter = document.getElementById("reading-date-filter");
    readingDateFilter?.addEventListener("change", () => {
        const rows = document.querySelectorAll(".meter-readings tbody tr[data-filter-value]");
        let visibleCount = 0;
        rows.forEach((row) => {
            const matches = !readingDateFilter.value || row.dataset.filterValue === readingDateFilter.value;
            row.hidden = !matches;
            if (matches) {
                visibleCount += 1;
            }
        });

        const emptyState = document.getElementById("readings-empty");
        if (emptyState) {
            emptyState.hidden = visibleCount > 0;
        }
    });

    menuToggle?.addEventListener("click", () => {
        sidebar?.classList.toggle("open");
        menuToggle.setAttribute("aria-expanded", sidebar?.classList.contains("open") ? "true" : "false");
    });

    document.addEventListener("click", (event) => {
        if (sidebar?.classList.contains("open")
            && !sidebar.contains(event.target)
            && !menuToggle?.contains(event.target)) {
            sidebar.classList.remove("open");
            menuToggle?.setAttribute("aria-expanded", "false");
        }
    });

    document.addEventListener("keydown", (event) => {
        if (event.key === "Escape") {
            sidebar?.classList.remove("open");
            menuToggle?.setAttribute("aria-expanded", "false");
        }
    });

    document.querySelectorAll("[data-select-all]").forEach((selectAll) => {
        selectAll.addEventListener("change", () => {
            document.querySelectorAll(`[data-selection="${selectAll.dataset.selectAll}"]:not(:disabled)`)
                .forEach((checkbox) => { checkbox.checked = selectAll.checked; });
        });
    });

    document.addEventListener("submit", (event) => {
        const form = event.target;
        if (!(form instanceof HTMLFormElement) || form.method.toLowerCase() !== "post") {
            return;
        }

        if (form.dataset.confirm && form.dataset.confirmed !== "true") {
            event.preventDefault();
            window.showConfirmDialog(
                form.dataset.confirmTitle || "Please confirm",
                form.dataset.confirmMessage || "Continue with this change?",
                () => {
                    form.dataset.confirmed = "true";
                    form.requestSubmit(form.querySelector("[type=submit]"));
                });
            return;
        }

        if (form.dataset.submitting === "true") {
            event.preventDefault();
            return;
        }

        form.dataset.submitting = "true";
        form.querySelectorAll("[type=submit]").forEach((button) => {
            button.disabled = true;
            if (button.dataset.savingLabel) {
                button.dataset.originalLabel = button.textContent;
                button.textContent = button.dataset.savingLabel;
            }
        });
    });
})();
