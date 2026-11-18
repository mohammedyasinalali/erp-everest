/**
 * A random temporary password that meets the server's rules (10+ characters, a lowercase letter
 * and a digit). Easy to read out or type: no look-alike characters such as l/1 or o/0.
 */
export function generatePassword(length = 12): string {
  const letters = 'abcdefghjkmnpqrstuvwxyz'
  const digits = '23456789'
  const all = letters + digits
  const random = new Uint32Array(length)
  crypto.getRandomValues(random)
  const chars = Array.from(random, (n) => all[n % all.length])
  // Guarantee at least one letter and one digit.
  chars[0] = letters[random[0] % letters.length]
  chars[length - 1] = digits[random[length - 1] % digits.length]
  return chars.join('')
}

/** Mirrors the server's password rules so problems show before sending. */
export function passwordProblems(password: string): ('length' | 'lower' | 'digit')[] {
  const problems: ('length' | 'lower' | 'digit')[] = []
  if (password.length < 10) problems.push('length')
  if (!/[a-z]/.test(password)) problems.push('lower')
  if (!/[0-9]/.test(password)) problems.push('digit')
  return problems
}
