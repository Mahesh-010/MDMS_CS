(() => {
    const root = document.documentElement;
    const themeToggle = document.getElementById("theme-toggle");
    const menuToggle = document.getElementById("menu-toggle");
    const sidebar = document.getElementById("app-sidebar");
    const roleSelect = document.getElementById("role-select");
    const roleNavigation = document.getElementById("role-navigation");
    const userNavigation = roleNavigation
        ? Array.from(roleNavigation.childNodes, (node) => node.cloneNode(true))
        : [];
    const roleNavigationItems = {
        "zone-admin": {
            label: "Zone Admin",
            sections: ["ZONE OVERVIEW", "Dashboard", "Meter management", "User management", "Reports & analytics", "Alerts", "Settings"]
        },
        "enterprise-admin": {
            label: "Enterprise Admin",
            sections: ["ORGANISATION", "Dashboard", "Zone management", "Meter management", "User & role management", "Reports & analytics", "Audit logs", "Settings"]
        }
    };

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

    roleSelect?.addEventListener("change", () => {
        if (!roleNavigation) {
            return;
        }

        const roleCopy = document.querySelector(".role-copy small");
        if (roleSelect.value === "end-user") {
            roleNavigation.replaceChildren(...userNavigation.map((node) => node.cloneNode(true)));
            roleNavigation.setAttribute("aria-label", "End-user navigation");
            if (roleCopy) {
                roleCopy.textContent = "End-user";
            }
            return;
        }

        const preview = roleNavigationItems[roleSelect.value];
        if (!preview) {
            return;
        }

        roleNavigation.replaceChildren();
        roleNavigation.setAttribute("aria-label", `${preview.label} navigation preview`);
        const caption = document.createElement("span");
        caption.className = "nav-caption";
        caption.textContent = preview.sections[0];
        roleNavigation.append(caption);

        preview.sections.slice(1).forEach((label) => {
            const item = document.createElement("span");
            item.className = "side-link role-link-disabled";
            item.setAttribute("aria-disabled", "true");
            item.textContent = label;
            roleNavigation.append(item);
        });

        const note = document.createElement("p");
        note.className = "role-preview-note";
        note.textContent = "Admin pages are outside this frontend module.";
        roleNavigation.append(note);
        if (roleCopy) {
            roleCopy.textContent = `${preview.label} · preview`;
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
