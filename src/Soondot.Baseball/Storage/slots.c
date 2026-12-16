// Narrow POSIX ABI: nonnegative result or negative errno, captured in C.
#define _GNU_SOURCE
#define _DARWIN_C_SOURCE
#define _FILE_OFFSET_BITS 64
#include <errno.h>
#include <dirent.h>
#include <string.h>
#include <fcntl.h>
#include <stdio.h>
#include <stdint.h>
#include <sys/file.h>
#include <sys/stat.h>
#include <unistd.h>

static int status(int result) { return result < 0 ? -errno : result; }
int directory(const char *path) {
    return status(open(path, O_DIRECTORY | O_RDONLY | O_CLOEXEC | O_NOFOLLOW));
}
int exclusive(int fd) { return status(flock(fd, LOCK_EX | LOCK_NB)); }
int occupied(int dir) {
    int fd = openat(dir, ".", O_DIRECTORY | O_RDONLY | O_CLOEXEC);
    if (fd < 0) return -errno;
    DIR *stream = fdopendir(fd);
    if (!stream) {
        int error = errno;
        return close(fd) && error != EIO ? -errno : -error;
    }
    int result;
    for (;;) {
        errno = 0;
        struct dirent *entry = readdir(stream);
        if (!entry) { result = -errno; break; }
        if (strcmp(entry->d_name, ".") && strcmp(entry->d_name, "..")) {
            result = 1;
            break;
        }
    }
    return closedir(stream) && result != -EIO ? -errno : result;
}
int slot_open(int dir, const char *name, int create) {
    int flags = create ? O_CREAT | O_EXCL | O_WRONLY : O_RDONLY | O_NONBLOCK;
    return status(openat(dir, name, flags | O_NOFOLLOW | O_CLOEXEC, 0600));
}
int64_t slot_length(int fd) {
    struct stat st;
    if (fstat(fd, &st)) return -errno;
    if (!S_ISREG(st.st_mode)) return -EINVAL;
    return st.st_size;
}
int transfer(int fd, char *bytes, int offset, int count, int writing) {
    ssize_t n = writing ? write(fd, bytes + offset, count) : read(fd, bytes + offset, count);
    return status((int)n);
}
int sync_fd(int fd) { return status(fsync(fd)); }
int close_fd(int fd) { return status(close(fd)); }
int replace_slot(int dir, const char *from, const char *to) {
    return status(renameat(dir, from, dir, to));
}
int error_kind(int e) {
    if (e == ENOENT) return 1;
    if (e == ENOSPC || e == EDQUOT) return 2;
    if (e == EACCES || e == EPERM || e == EROFS) return 3;
    if (e == EWOULDBLOCK || e == EAGAIN) return 4;
    if (e == EXDEV) return 5;
    if (e == EINVAL || e == ENOTSUP || e == EOPNOTSUPP || e == ENOSYS) return 6;
    if (e == EIO) return 7;
    return 0;
}
