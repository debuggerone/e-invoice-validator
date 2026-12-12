"""Preserve notices from the authenticated FNFE source archive."""


def preserve_repository_license(source, commit, bundle):
    name = f'France_RFE-{commit}/LICENSE'
    matches = [item for item in source.infolist() if item.filename == name]
    if len(matches) != 1 or matches[0].file_size > 100_000:
        raise ValueError('Missing, duplicate or oversized FNFE license')
    notice = bundle / 'upstream-notices'
    notice.mkdir()
    (notice / 'FNFE-REPOSITORY-LICENSE.txt').write_bytes(source.read(matches[0]))
