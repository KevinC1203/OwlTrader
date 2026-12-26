/** Toolbar dropdown menus: close on item click, outside click, or Escape. */
export function bindQmDropdowns(root: ParentNode = document): () => void {
  const cleanups: Array<() => void> = [];

  root.querySelectorAll<HTMLElement>('.owl-qm__dropdown').forEach((dropdown) => {
    const trigger = dropdown.querySelector<HTMLButtonElement>('.owl-qm__dropdown-trigger');
  const menu = dropdown.querySelector<HTMLElement>('.owl-qm__dropdown-menu');
    if (!trigger || !menu) {
      return;
    }

    const close = (): void => {
      menu.hidden = true;
      trigger.setAttribute('aria-expanded', 'false');
    };

    const open = (): void => {
      root.querySelectorAll<HTMLElement>('.owl-qm__dropdown-menu').forEach((m) => {
        if (m !== menu) {
          m.hidden = true;
        }
      });
      root.querySelectorAll<HTMLElement>('.owl-qm__dropdown-trigger').forEach((t) => {
        if (t !== trigger) {
          t.setAttribute('aria-expanded', 'false');
        }
      });
      menu.hidden = false;
      trigger.setAttribute('aria-expanded', 'true');
    };

    const onTriggerClick = (ev: MouseEvent): void => {
      ev.stopPropagation();
      if (menu.hidden) {
        open();
      } else {
        close();
      }
    };

    const onDocClick = (ev: MouseEvent): void => {
      if (!dropdown.contains(ev.target as Node)) {
        close();
      }
    };

    const onKey = (ev: KeyboardEvent): void => {
      if (ev.key === 'Escape') {
        close();
      }
    };

    menu.querySelectorAll('button, [role="menuitem"]').forEach((item) => {
      item.addEventListener('click', () => close());
    });

    trigger.addEventListener('click', onTriggerClick);
    document.addEventListener('click', onDocClick);
    document.addEventListener('keydown', onKey);

    cleanups.push(() => {
      trigger.removeEventListener('click', onTriggerClick);
      document.removeEventListener('click', onDocClick);
      document.removeEventListener('keydown', onKey);
    });
  });

  return () => cleanups.forEach((fn) => fn());
}