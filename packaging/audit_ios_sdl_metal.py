#!/usr/bin/env python3
"""Require SDL UIKit device hooks for native Metal window creation."""
import argparse
from build_ios_sdl_metal import audit_app, audit_archive


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('archive', nargs='?')
    parser.add_argument('--app', help='Audit the final signed app executable mouse fallback revision')
    args = parser.parse_args()
    if bool(args.archive) == bool(args.app):
        parser.error('Specify one SDL archive or --app bundle')
    if args.app:
        audit_app(args.app)
        print('PASS signed app SDL UIKit mouse fallback revision')
    else:
        audit_archive(args.archive)
        print('PASS SDL UIKit native Metal device hooks and mouse fallback revision')


if __name__ == '__main__':
    main()
