export interface NameValidationResult {
  valid: boolean;
  value: string;
  error?: string;
}

const USERNAME_MIN_LENGTH = 1;
const USERNAME_MAX_LENGTH = 32;
// Display names: letters, numbers, spaces, underscores, hyphens, periods.
const SAFE_DISPLAY_NAME_PATTERN = /^[A-Za-z0-9 _.-]+$/;
// Usernames are identity: lowercase, no spaces. Matches the C# UsernameRegex.
const SAFE_USERNAME_PATTERN = /^[a-z0-9_.-]+$/;

export function validateUsername(rawName: string | null | undefined): NameValidationResult {
  const trimmed = (rawName ?? '').trim().toLowerCase();

  if (trimmed.length < USERNAME_MIN_LENGTH) {
    return {
      valid: false,
      value: trimmed,
      error: 'Username cannot be empty.'
    };
  }

  if (trimmed.length > USERNAME_MAX_LENGTH) {
    return {
      valid: false,
      value: trimmed,
      error: `Username must be ${USERNAME_MAX_LENGTH} characters or fewer.`
    };
  }

  if (!SAFE_USERNAME_PATTERN.test(trimmed)) {
    return {
      valid: false,
      value: trimmed,
      error: 'Usernames may only contain lowercase letters, numbers, underscores (_), hyphens (-), or periods (.). No spaces.'
    };
  }

  return {
    valid: true,
    value: trimmed
  };
}

export function validatePlayerName(rawName: string | null | undefined): NameValidationResult {
  const trimmed = (rawName ?? '').trim();

  if (trimmed.length < USERNAME_MIN_LENGTH) {
    return {
      valid: false,
      value: trimmed,
      error: 'Display name cannot be empty.'
    };
  }

  if (trimmed.length > USERNAME_MAX_LENGTH) {
    return {
      valid: false,
      value: trimmed,
      error: `Display name must be ${USERNAME_MAX_LENGTH} characters or fewer.`
    };
  }

  if (!SAFE_DISPLAY_NAME_PATTERN.test(trimmed)) {
    return {
      valid: false,
      value: trimmed,
      error: 'Use only letters, numbers, spaces, underscores (_), hyphens (-), or periods (.).'
    };
  }

  return {
    valid: true,
    value: trimmed
  };
}

export function validatePlayerList(
  players: ReadonlyArray<{ username?: string | null; displayName?: string | null }>
): string | null {
  if (!players.length) {
    return 'Add at least one player before starting a tournament.';
  }

  for (let i = 0; i < players.length; i++) {
    const p = players[i];
    const usernameCheck = validateUsername(p.username);
    if (!usernameCheck.valid) {
      return `Player ${i + 1} username: ${usernameCheck.error}`;
    }

    if (p.displayName !== undefined && p.displayName !== null && p.displayName.trim() !== '') {
      const displayCheck = validatePlayerName(p.displayName);
      if (!displayCheck.valid) {
        return `Player ${i + 1} display name: ${displayCheck.error}`;
      }
    }
  }

  return null;
}