# -*- coding: utf-8 -*-
"""Publie une nouvelle version d'Ampleur.
Usage : python scripts/release.py 1.0.1
Il faut d'abord écrire release-notes/v1.0.1.md. Le script met à jour la version, crée le commit et le tag, puis les envoie :
GitHub Actions teste, compile et publie la release."""
import os, re, subprocess, sys

os.chdir(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
if len(sys.argv) != 2 or not re.fullmatch(r'\d+\.\d+\.\d+', sys.argv[1]):
    sys.exit('Usage : python scripts/release.py X.Y.Z')
v = sys.argv[1]
if not os.path.exists(f'release-notes/v{v}.md'):
    sys.exit(f"Écris d'abord release-notes/v{v}.md")

p = 'src/Ampleur.csproj'
s = open(p, encoding='utf-8').read()
open(p, 'w', encoding='utf-8').write(re.sub(r'<Version>[^<]+</Version>', f'<Version>{v}</Version>', s, count=1))

def git(*a):
    print('> git', ' '.join(a[:3]))
    subprocess.run(['git', '-c', 'user.name=PrimeSyntaxTiktok', '-c', 'user.email=PrimeSyntaxTiktok@users.noreply.github.com', *a], check=True)

git('add', '-A')
if subprocess.run(['git', 'diff', '--cached', '--quiet']).returncode:
    git('commit', '-m', f'Ampleur v{v}\n\nCo-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>')
git('tag', f'v{v}')
git('push', '-u', 'origin', 'main')
git('push', 'origin', f'v{v}')
print(f'v{v} envoyée : https://github.com/PrimeSyntaxTiktok/Ampleur/actions')
