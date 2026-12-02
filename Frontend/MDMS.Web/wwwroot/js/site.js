(() => {
    const root = document.documentElement;
    const themeToggle = document.getElementById("theme-toggle");
    const menuToggle = document.getElementById("menu-toggle");
    const sidebar = document.getElementById("app-sidebar");
    const roleNavigation = document.getElementById("role-navigation");
    const userNavigation = roleNavigation
        ? Array.from(roleNavigation.childNodes, (node) => node.cloneNode(true))
        : [];
    const roleNavigationItems = {
        "zone-admin": {
            label: "Zone Admin",
            links: [
                ["⌂", "Dashboard", "/zone/dashboard"],
                ["⌖", "Meter management", "/zone/meters"],
                ["♙", "User management", "/zone/users"],
                ["▤", "Reports & analytics", "/zone/reports"],
                ["♧", "Alerts", "/zone/alerts"],
                ["⚙", "Settings", "/zone/settings"]
            ]
        },
        "enterprise-admin": {
            label: "Enterprise Admin",
            links: [
                ["⌂", "Dashboard", "/Enterprise/Dashboard"],
                ["♙", "User management", "/Enterprise/Users"]
            ],
            sections: ["ORGANISATION", "Zone management", "Meter management", "Reports & analytics", "Audit logs", "Settings"]
        }
    };

    const renderRoleNavigation = (role) => {
        if (!roleNavigation) {
            return;
        }

        const preview = roleNavigationItems[role];
        if (!preview) {
            roleNavigation.replaceChildren(...userNavigation.map((node) => node.cloneNode(true)));
            roleNavigation.setAttribute("aria-label", "End-user navigation");
            return;
        }

        roleNavigation.replaceChildren();
        roleNavigation.setAttribute("aria-label", `${preview.label} navigation`);
        const caption = document.createElement("span");
        caption.className = "nav-caption";
        caption.textContent = role === "zone-admin" ? "ZONE OVERVIEW" : preview.sections[0];
        roleNavigation.append(caption);

        if (preview.links) {
            const currentPath = window.location.pathname.replace(/\/$/, "");
            preview.links.forEach(([icon, label, href]) => {
                const item = document.createElement("a");
                item.className = `side-link${currentPath === href || (href !== "/zone/dashboard" && currentPath.startsWith(`${href}/`)) ? " active" : ""}`;
                item.href = href;
                const navIcon = document.createElement("span");
                navIcon.className = "nav-icon";
                navIcon.setAttribute("aria-hidden", "true");
                navIcon.textContent = icon;
                item.append(navIcon, document.createTextNode(label));
                roleNavigation.append(item);
            });
        }

        if (preview.sections) {
            preview.sections.slice(1).forEach((label) => {
                const item = document.createElement("span");
                item.className = "side-link role-link-disabled";
                item.setAttribute("aria-disabled", "true");
                item.textContent = label;
                roleNavigation.append(item);
            });
            const note = document.createElement("p");
            note.className = "role-preview-note";
            note.textContent = "Enterprise pages are not yet available in this preview.";
            roleNavigation.append(note);
        }

    };

    const currentRole = document.querySelector(".role-switch")?.dataset.role;
    if (currentRole === "ZoneAdmin") {
        renderRoleNavigation("zone-admin");
    } else if (currentRole === "EnterpriseAdmin") {
        renderRoleNavigation("enterprise-admin");
    }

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
