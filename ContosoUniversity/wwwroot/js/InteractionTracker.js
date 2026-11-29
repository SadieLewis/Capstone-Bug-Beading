//Will track user interactions like hovering, clicking, and time spent on pages
// use strict prevents interference with other js
(() => {
    "use strict";

    const MIN_HOVER_MS = 500;
    const MAX_HOVER_MS = 20000;
    const MAX_PAGE_MS = 40000;

    let activeHover = null;

    //For the love of god, please stop tracking my identity pages
    if (window.location.pathname.toLowerCase().startsWith("/identity")) {
        return;
    }

    //Page duration tracking
    let pageStart =
        document.visibilityState === "visible" ? Date.now() : null;
    let pageElapsed = 0;
    let pageRecorded = false;

    //Send each interaction to the ASP.NET Core API
    function saveInteraction(record) {
        fetch("/api/interactions", {
            method: "POST",
            headers: {
                "Content-Type": "application/json"
            },
            credentials: "same-origin",
            keepalive: true,
            body: JSON.stringify(record)
        })
        .then(response => {
            if (!response.ok) {
                console.warn(
                    "[Bug Beading Tracking] Save rejected:",
                    response.status
                );
            }
        })
        .catch(error => {
            console.error(
                "[Bug Beading Tracking] Unable to save:",
                error
            );
        });
    }

    //Identify tracked elements
    function getTrackedElement(target) {
        if (!(target instanceof Element)) return null;
        const image = target.closest("[data-track-image]");
        if (image) {
            return {
                element: image,
                type: "image"
            };
        }
        const tracked = target.closest("[data-track]");
        if (tracked) {
            return {
                element: tracked,
                type: "element"
            };
        }
        return null;
    }

    //Records an interaction and sends it to SQLite through the API, trying it for now to see if it works
    function recordInteraction(type, element, duration = 0) {
        const productElement = element?.closest("[data-product-id]");
        const rawProductId =
            element?.dataset?.productId ||
            productElement?.dataset?.productId ||
            null;
        const productId = rawProductId
            ? Number(rawProductId)
            : null;
        const record = {
            interactionType: type,
            elementType:
                element?.dataset?.track ||
                (type.startsWith("image") ? "image" : "page"),
            productId:
                Number.isInteger(productId) && productId > 0
                    ? productId
                    : null,
            durationMilliseconds: Math.round(duration),
            page: window.location.pathname,
            timestamp: new Date().toISOString()
        };
        console.log("[Bug Beading Tracking]", record);
        saveInteraction(record);
    }

    //Finish current hover
    function finishHover() {
        if (!activeHover) return;
        const hover = activeHover;
        clearTimeout(hover.qualificationTimeout);
        clearTimeout(hover.maxTimeout);
        const duration = Math.min(
            Date.now() - hover.startedAt,
            MAX_HOVER_MS
        );
        if (hover.qualified) {
            recordInteraction(
                hover.type,
                hover.element,
                duration,
            );
        }
        //debug, see if hover worked/registered
        console.log("[Tracker Debug] Hover finished:", {
            qualified: hover.qualified,
            duration: duration,
            type: hover.type
        })
        activeHover = null;
    }

    //Start a new hover, I think it's broken :(
    function startHover(element, type) {
        finishHover();
        const hover = {
            element,
            type,
            startedAt: Date.now(),
            qualified: false,
            qualificationTimeout: null,
            maxTimeout: null
        };
        activeHover = hover;
        hover.qualificationTimeout = setTimeout(() => {
            if (activeHover !== hover) return;
            hover.qualified = true;
            //debug that it qualified
            console.log("[Tracker Debug] Hover qualified:", hover.type);
        }, MIN_HOVER_MS);
        hover.maxTimeout = setTimeout(() => {
            if (activeHover === hover) {
                finishHover();
            }
        }, MAX_HOVER_MS);
    }

    //Detect when the mouse enters a tracked element.
    document.addEventListener("pointerover", event => {
        if (event.pointerType !== "mouse") return;
        const tracked = getTrackedElement(event.target);
        if (!tracked) return;
        const related = getTrackedElement(event.relatedTarget);
        if (related?.element === tracked.element) return;
        let interactionType = "hover";
        if (tracked.type === "image") {
            interactionType = "image_hover";
        } else if (
            tracked.element.dataset.track === "product-name"
        ) {
            interactionType = "title_hover";
        }
        startHover(tracked.element, interactionType);
    });

    //Resets the one-second timer whenever the mouse moves, including movement in the same tracked element (pain in my butt :C)
    document.addEventListener("pointermove", event => {
        if (event.pointerType !== "mouse") return;
        if (!activeHover) return;
        const current = getTrackedElement(event.target);
        if (current?.element !== activeHover.element) return;
        const hover = activeHover;
        if (hover.qualified) return; 
        clearTimeout(hover.qualificationTimeout);
        hover.qualificationTimeout = setTimeout(() => {
            if (activeHover !== hover) return;
            hover.qualified = true;
            //debug again
            console.log("[Tracker Debug] Hover qualified:",hover.type);
        }, MIN_HOVER_MS);
    });

    //Detect when the mouse leaves a tracked element
    document.addEventListener("pointerout", event => {
        if (event.pointerType !== "mouse") return;
        if (!activeHover) return;
        const current = getTrackedElement(event.target);
        const related = getTrackedElement(event.relatedTarget);
        // Only finish the hover when the mouse actually leaves the currently tracked element.
        if (current?.element === activeHover.element && related?.element !== activeHover.element) {
            finishHover();
        }
    });

    //Track clicks
    document.addEventListener("click", event => {
        const tracked = getTrackedElement(event.target);

        if (!tracked) return;

        recordInteraction(
            tracked.type === "image" ? "image_click" : "click",
            tracked.element
        );
    });
    //Accumulate visible page time
    function accumulatePageTime() {
        if (pageStart === null) return;

        pageElapsed += Date.now() - pageStart;
        pageStart = null;
    }
    //Record total page duration
    function finishPage() {
        if (pageRecorded) return;
        accumulatePageTime();
        if (pageElapsed > 0) {
            recordInteraction(
                "page_duration",
                null,
                Math.min(pageElapsed, MAX_PAGE_MS)
            );
        }
        pageRecorded = true;
    }
    //Browser tab visibility
    document.addEventListener("visibilitychange", () => {
        if (document.visibilityState === "hidden") {
            accumulatePageTime();
            finishHover();
        } else if (pageStart === null && !pageRecorded) {
            pageStart = Date.now();
        }
    });
    //Navigation and browser closure
    window.addEventListener("pagehide", () => {
        finishPage();
        finishHover();
    });
    console.log("Bug Beading interaction tracker initialized.");
})();