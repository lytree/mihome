//! 互联错误码：与 `MiHome.Interconnect.InterconnectErrors` 同一批字符串常量。

#[derive(Debug, Clone)]
pub struct InterconnectError {
    pub code: String,
    pub message: String,
}

impl InterconnectError {
    pub fn new(code: &str, message: impl Into<String>) -> Self {
        Self {
            code: code.to_string(),
            message: message.into(),
        }
    }

    pub fn invalid_params(message: impl Into<String>) -> Self {
        Self::new(errors::INVALID_PARAMS, message)
    }

    pub fn method_not_found(message: impl Into<String>) -> Self {
        Self::new(errors::METHOD_NOT_FOUND, message)
    }

    pub fn host_not_ready(message: impl Into<String>) -> Self {
        Self::new(errors::NATIVE_HOST_NOT_READY, message)
    }
}

impl std::fmt::Display for InterconnectError {
    fn fmt(&self, f: &mut std::fmt::Formatter<'_>) -> std::fmt::Result {
        write!(f, "{}", self.message)
    }
}

pub mod errors {
    pub const NATIVE_HOST_NOT_FOUND: &str = "NATIVE_HOST_NOT_FOUND";
    pub const NATIVE_HOST_NOT_READY: &str = "NATIVE_HOST_NOT_READY";
    pub const NATIVE_HOST_BUSY: &str = "NATIVE_HOST_BUSY";
    pub const NATIVE_RPC_TIMEOUT: &str = "NATIVE_RPC_TIMEOUT";
    pub const NATIVE_RPC_DISCONNECTED: &str = "NATIVE_RPC_DISCONNECTED";
    pub const ACCOUNT_REQUIRED: &str = "ACCOUNT_REQUIRED";
    pub const PERMISSION_REQUIRED: &str = "PERMISSION_REQUIRED";
    pub const DEVICE_NOT_FOUND: &str = "DEVICE_NOT_FOUND";
    pub const FEATURE_NOT_SUPPORTED: &str = "FEATURE_NOT_SUPPORTED";
    pub const NATIVE_OPERATION_FAILED: &str = "NATIVE_OPERATION_FAILED";
    pub const INVALID_PARAMS: &str = "INVALID_PARAMS";
    pub const METHOD_NOT_FOUND: &str = "-32601";
}
