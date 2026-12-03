(() => {
    const root = document.documentElement;
    const themeToggle = document.getElementById("theme-toggle");
    const menuToggle = document.getElementById("menu-toggle");
    const sidebar = document.getElementById("app-sidebar");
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
    });

    document.addEventListener("click", (event) => {
        if (sidebar?.classList.contains("open")
            && !sidebar.contains(event.target)
            && !menuToggle?.contains(event.target)) {
            sidebar.classList.remove("open");
        }
    });

    document.addEventListener("keydown", (event) => {
        if (event.key === "Escape") {
            sidebar?.classList.remove("open");
        }
    });
})();
