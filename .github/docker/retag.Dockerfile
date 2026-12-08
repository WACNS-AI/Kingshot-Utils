# syntax=docker/dockerfile:1
# Used by .github/workflows/image.yml when a push to main reuses the image a pull request run already built and tested
# for the same git tree. The only change is the commit the site reports (/healthz, APP_COMMIT): the merge commit instead
# of the pull request's test-merge commit, so deploy's readiness check and later sha-<commit> redeploys work as for a
# fresh build. Every layer, and so every file, stays the tested image's. No RUN step, so both platforms are just config.
ARG BASE
FROM ${BASE}
ARG GIT_SHA=unknown
ENV APP_COMMIT=$GIT_SHA
