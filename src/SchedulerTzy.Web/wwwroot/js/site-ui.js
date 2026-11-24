(() => {
    if (typeof document === 'undefined' || window.__schedulerTzySiteUiBound) {
        return;
    }

    window.__schedulerTzySiteUiBound = true;

    const signupPasswordSelector = 'input[data-password-rules="signup"]';

    document.addEventListener('click', (event) => {
        const scrollButton = event.target?.closest?.('[data-scroll-target]');
        if (scrollButton) {
            const scrollTargetId = scrollButton.getAttribute('data-scroll-target');
            const scrollEl = scrollTargetId ? document.getElementById(scrollTargetId) : null;
            scrollEl?.scrollIntoView({ behavior: 'smooth', inline: 'center', block: 'nearest' });
            return;
        }

        const toggleButton = event.target?.closest?.('[data-password-toggle]');
        if (!toggleButton) {
            return;
        }

        const targetId = toggleButton.getAttribute('data-password-toggle');
        const passwordInput = targetId ? document.getElementById(targetId) : null;
        if (!passwordInput) {
            return;
        }

        const nowRevealed = passwordInput.type !== 'text';
        passwordInput.type = nowRevealed ? 'text' : 'password';
        toggleButton.setAttribute('aria-pressed', String(nowRevealed));
        toggleButton.setAttribute('aria-label', nowRevealed ? 'Hide password' : 'Show password');
        toggleButton.textContent = nowRevealed ? 'Hide' : 'Show';
    });

    document.addEventListener(
        'invalid',
        (event) => {
            const passwordInput = event.target;
            if (!passwordInput?.matches?.(signupPasswordSelector)) {
                return;
            }

            if (passwordInput.validity.valueMissing) {
                passwordInput.setCustomValidity('Please enter a password.');
                passwordInput.setAttribute('aria-invalid', 'true');
            } else if (passwordInput.validity.tooShort || passwordInput.validity.patternMismatch) {
                passwordInput.setCustomValidity('At least 8 characters including a number.');
                passwordInput.setAttribute('aria-invalid', 'true');
            } else {
                passwordInput.setCustomValidity('');
                passwordInput.removeAttribute('aria-invalid');
            }
        },
        true
    );

    document.addEventListener('input', (event) => {
        const passwordInput = event.target;
        if (!passwordInput?.matches?.(signupPasswordSelector)) {
            return;
        }

        passwordInput.setCustomValidity('');
        passwordInput.removeAttribute('aria-invalid');
    });
})();
