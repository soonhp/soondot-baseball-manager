// Test-only ABI variant. Arm after opening; never retry a real close.
#define transfer real_transfer
#define close_fd real_close
#define slot_open real_open
#include "../../../src/Soondot.Baseball/Storage/slots.c"
#undef transfer
#undef close_fd
#undef slot_open

static int mode, failed, closes, markers;
void arm(int writing) { mode = writing + 1; }
int close_count(void) { return closes; }
int marker_count(void) { return markers; }

int transfer(int fd, char *bytes, int offset, int count, int writing) {
    if (mode == writing + 1) {
        failed = 1;
        return -EIO;
    }
    return real_transfer(fd, bytes, offset, count, writing);
}
int close_fd(int fd) {
    int result = real_close(fd);
    if (!failed) return result;
    ++closes;
    return result ? result : -ENOSPC;
}
int slot_open(int dir, const char *name, int create) {
    if (failed && create && !strcmp(name, ".media-error")) {
        ++markers;
        return -ENOSPC;
    }
    return real_open(dir, name, create);
}