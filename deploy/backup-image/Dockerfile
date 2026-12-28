# The backup job: PostgreSQL's own tools for the daily backup and its restore test, plus what the copy off the server
# needs (R10-04): age encrypts each backup with a public key before it leaves, rclone sends it to S3-compatible storage.
FROM postgres:17-alpine
RUN apk add --no-cache age rclone
